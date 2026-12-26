// <copyright file="BotSiege.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

using MUnique.OpenMU.DataModel.Configuration;
using MUnique.OpenMU.GameLogic.CastleSiege;
using MUnique.OpenMU.GameLogic.CastleSiege.NPC;
using MUnique.OpenMU.GameLogic.Offline;
using MUnique.OpenMU.Interfaces;
using MUnique.OpenMU.Pathfinding;

/// <summary>
/// A castle siege between the alliance of a player and an alliance of bots. It decides once per second
/// what each bot does.
/// </summary>
/// <remarks>
/// The attackers break the gates line by line, all of them the same gate of a line, and go through the
/// entrance behind the last line to the hall with the crown. Two of them hold the switches there. The crown
/// is left to the players, unless nobody of them takes it. The defenders stand behind the gates of all lines
/// and in the hall: those who hit over a gate at the first line, and those who need the close combat at the
/// other posts. Those who were killed defend the line which is under attack. The places at which both sides
/// respawn move on with it.
/// </remarks>
internal sealed class BotSiege
{
    /// <summary>
    /// The distance to the crown within which a player is expected to take it.
    /// </summary>
    private const int CrownRange = 3;

    /// <summary>
    /// The least number of attackers in the hall before a bot takes the crown, because two of them hold the switches.
    /// </summary>
    private const int MinimumCrownTeam = 3;

    /// <summary>
    /// The highest distance to a gate from which the attackers break it.
    /// </summary>
    private const int MaximumGateDistance = 3;

    /// <summary>
    /// The number of steps from the gate which is under attack to the place where the attackers respawn.
    /// </summary>
    private const int AttackersCampDistance = 30;

    /// <summary>
    /// The number of steps from the gate which is under attack to the place where the defenders respawn. It's
    /// shorter than the one of the attackers, but nobody should be back in the fight at once.
    /// </summary>
    private const int DefendersCampDistance = 20;

    /// <summary>
    /// The number of steps from the last gate to the places where both sides respawn as soon as it's broken, because
    /// the fight goes on in the hall.
    /// </summary>
    private const int CampDistanceForHall = 10;

    /// <summary>
    /// How long the bots leave the crown to the players, after they got hold of both switches for the first time.
    /// </summary>
    private static readonly TimeSpan CrownPatience = TimeSpan.FromMinutes(1);

    private readonly OfflinePlayer?[] _switchHolders = new OfflinePlayer?[2];
    private readonly List<BotSiegeOrder> _orders = [];
    private (Point Gate, bool IsBroken)? _camps;
    private OfflinePlayer? _crownTaker;
    private DateTime? _switchesTakenUtc;
    private Guid? _ownerGuildId;

    /// <summary>
    /// Initializes a new instance of the <see cref="BotSiege"/> class.
    /// </summary>
    /// <param name="host">The player who started the siege.</param>
    /// <param name="context">The castle siege context.</param>
    /// <param name="battle">The requested battle.</param>
    /// <param name="map">The map.</param>
    /// <param name="field">The way through the castle.</param>
    /// <param name="now">The current time.</param>
    public BotSiege(Player host, CastleSiegeContext context, CastleSiegeRequestedBattle battle, GameMap map, BotSiegeField field, DateTime now)
    {
        this.Host = host;
        this.HostName = host.Name;
        this.Context = context;
        this.Battle = battle;
        this.Map = map;
        this.Field = field;
        this.LastHumanUtc = now;

        // The fight goes on around the crown. Without it, whoever happens to stand beside it would take it from the players.
        battle.CanSealCrown = player => IsHuman(player) || ReferenceEquals(player, this._crownTaker);
    }

    /// <summary>
    /// Gets the player who started the siege.
    /// </summary>
    public Player Host { get; }

    /// <summary>
    /// Gets the name of the character who started the siege.
    /// </summary>
    public string HostName { get; }

    /// <summary>
    /// Gets the castle siege context.
    /// </summary>
    public CastleSiegeContext Context { get; }

    /// <summary>
    /// Gets the requested battle.
    /// </summary>
    public CastleSiegeRequestedBattle Battle { get; }

    /// <summary>
    /// Gets the number of defenders who should guard the hall from the beginning.
    /// </summary>
    public int HallGuards { get; init; }

    /// <summary>
    /// Gets the map.
    /// </summary>
    public GameMap Map { get; }

    /// <summary>
    /// Gets the way through the castle.
    /// </summary>
    public BotSiegeField Field { get; }

    /// <summary>
    /// Gets the orders of the bots which take part.
    /// </summary>
    public IReadOnlyList<BotSiegeOrder> Orders => this._orders;

    /// <summary>
    /// Gets a value indicating whether the sides may fight each other already.
    /// </summary>
    public bool IsFighting => this.Context.CurrentState == CastleSiegeState.Start && this.IsActive;

    /// <summary>
    /// Gets a value indicating whether the siege isn't over yet.
    /// </summary>
    public bool IsActive => ReferenceEquals(this.Context.RequestedBattle, this.Battle);

    /// <summary>
    /// Gets the index of the line of gates which is under attack. It's the number of lines when the way to the hall is free.
    /// </summary>
    public int Stage { get; private set; }

    /// <summary>
    /// Gets or sets the time at which a human player was on the map the last time.
    /// </summary>
    public DateTime LastHumanUtc { get; set; }

    /// <summary>
    /// Gets a value indicating whether the attackers hold both switches.
    /// </summary>
    public bool AreSwitchesTaken => this.Context.IsCrownAvailable;

    private int HallPost => this.Field.GateLines.Count;

    /// <summary>
    /// Gets the posts of the defenders: some guard the hall, half of the others the first line, and the rest the lines behind it.
    /// </summary>
    /// <param name="count">The number of defenders.</param>
    /// <param name="hallGuards">The number of defenders who should guard the hall.</param>
    /// <param name="lineCount">The number of lines.</param>
    /// <returns>The index of the line for each defender, or the number of lines for the hall.</returns>
    public static IReadOnlyList<int> GetPosts(int count, int hallGuards, int lineCount)
    {
        // At least two thirds of a small side stay outside, because the hall can't be reached before the gates are broken.
        var guards = Math.Min(hallGuards, count / 3);
        var result = Enumerable.Repeat(lineCount, guards).ToList();
        var rest = count - guards;
        for (var line = 0; line < lineCount; line++)
        {
            var share = line == lineCount - 1 ? rest : (rest + 1) / 2;
            result.AddRange(Enumerable.Repeat(line, share));
            rest -= share;
        }

        return result;
    }

    /// <summary>
    /// Adds bots to one side.
    /// </summary>
    /// <param name="bots">The bots.</param>
    /// <param name="isAttacker">Whether they are attackers.</param>
    public void AddBots(IReadOnlyList<OfflinePlayer> bots, bool isAttacker)
    {
        var free = bots.Where(bot => !BotPartyHandler.HasHumanCompanion(bot)).ToList();
        var orders = free.Select((bot, index) => new BotSiegeOrder(this, bot, isAttacker, index))
            .Concat(bots.Except(free).Select(bot => new BotSiegeOrder(this, bot, isAttacker, 0) { IsEscort = true }));
        foreach (var order in orders)
        {
            this._orders.Add(order);
            order.Bot.SiegeOrder = order;
        }

        if (!isAttacker)
        {
            this.AssignPosts();
        }
    }

    /// <summary>
    /// Gives the bots which left the team of their player a place among the other bots of their side.
    /// </summary>
    public void EnlistDismissedEscorts()
    {
        foreach (var order in this._orders.Where(order => order.IsEscort && !BotPartyHandler.HasHumanCompanion(order.Bot)))
        {
            order.Index = this._orders.Count(other => !other.IsEscort && other.IsAttacker == order.IsAttacker);
            order.HitsOverGate = order.AttackRange > MaximumGateDistance;
            order.IsDeploying = !order.IsAttacker;
            order.IsEscort = false;
        }
    }

    /// <summary>
    /// Assigns the defenders to their posts, and lets them be brought there. As long as the gates are closed, only those
    /// who hit from a distance can fight, so they get the first line. The close combat fighters guard the hall and the
    /// other lines, or wait in the second row until the gate breaks.
    /// </summary>
    public void AssignPosts()
    {
        var defenders = this._orders
            .Where(order => order is { IsAttacker: false, IsEscort: false })
            .OrderBy(order => order.AttackRange)
            .ToList();
        var posts = GetPosts(defenders.Count, this.HallGuards, this.Field.GateLines.Count).OrderDescending();
        foreach (var (order, index, post) in defenders.Zip(Enumerable.Range(0, defenders.Count), posts))
        {
            order.Index = index;
            order.Post = post;
            order.HitsOverGate = order.AttackRange > MaximumGateDistance;
            order.IsDeploying = true;
        }
    }

    /// <summary>
    /// Finds the opponent whom the bot should attack: preferably one who holds a switch or the crown, or the one
    /// it already fights, and otherwise the closest one. Opponents behind a closed gate only count when the bot
    /// can hit them from where it stands.
    /// </summary>
    /// <param name="bot">The bot.</param>
    /// <param name="range">The range in which the bot looks for opponents.</param>
    /// <param name="attackRange">The attack range of the bot.</param>
    /// <param name="current">The current target of the bot.</param>
    /// <param name="isExcluded">A function which determines whether an opponent can't be attacked for another reason.</param>
    /// <returns>The opponent, or <c>null</c>.</returns>
    public Player? FindOpponent(OfflinePlayer bot, int range, byte attackRange, IAttackable? current = null, Func<Player, bool>? isExcluded = null)
    {
        if (!this.IsFighting)
        {
            return null;
        }

        return this.Map.GetAttackablesInRange(bot.Position, range)
            .OfType<Player>()
            .Where(player => BotWarRules.IsAttackableOpponent(bot, player)
                             && isExcluded?.Invoke(player) != true
                             && (player.IsInRange(bot.Position, attackRange)
                                 || !this.Context.NpcController.IsLineBlockedByClosedGate(bot.Position, player.Position)))
            .OrderByDescending(this.HoldsKeyPlace)
            .ThenByDescending(player => ReferenceEquals(player, current))
            .ThenBy(player => player.GetDistanceTo(bot))
            .FirstOrDefault();
    }

    /// <summary>
    /// Gets the gate which the bot should destroy when no opponent is around: the one of its task, or if it follows
    /// a player, the one in front of both.
    /// </summary>
    /// <param name="order">The order of the bot.</param>
    /// <returns>The gate, or <c>null</c>.</returns>
    public CastleSiegeAttackableNpc? FindStructure(BotSiegeOrder order)
    {
        if (!this.IsFighting || !order.IsAttacker)
        {
            return null;
        }

        var position = order.Bot.Position;
        var structure = order.IsEscort
            ? this.GetStandingGates().Values.MinBy(gate => BotSiegeField.GetDistance(gate.Position, position))
            : order.Task?.Structure;
        return structure is { IsAlive: true } && this.Field.IsOutside(position, structure.Position) && structure.IsInRange(position, order.StructureRange)
            ? structure
            : null;
    }

    /// <summary>
    /// Determines whether both players fight against each other.
    /// </summary>
    /// <param name="player">The one player.</param>
    /// <param name="other">The other player.</param>
    /// <returns><c>true</c>, if they are opponents; otherwise, <c>false</c>.</returns>
    public bool AreOpponents(Player player, Player other) => this.IsActive && this.Context.AreOnOpposingSides(player, other);

    /// <summary>
    /// Gets the gates which still stand.
    /// </summary>
    /// <returns>The gates by their positions.</returns>
    public Dictionary<Point, CastleSiegeGate> GetStandingGates()
        => this.Context.NpcController.GetRuntimeSnapshot()
            .Select(runtime => runtime.SpawnedInstance)
            .OfType<CastleSiegeGate>()
            .Where(gate => gate.IsAlive)
            .ToDictionary(gate => new Point(gate.Position.X, gate.Position.Y));

    /// <summary>
    /// Gives each bot its current task.
    /// </summary>
    /// <param name="now">The current time.</param>
    public void Update(DateTime now)
    {
        if (this.Context.CurrentState is not (CastleSiegeState.Ready or CastleSiegeState.Start) || !this.IsActive)
        {
            this._orders.ForEach(order => order.Task = null);
            return;
        }

        foreach (var order in this._orders)
        {
            order.IsAttacker = IsAttackingSide(this.Context.GetTrackedPlayerJoinSide(order.Bot));
        }

        var gates = this.GetStandingGates();
        var stage = this.Field.GateLines.TakeWhile(line => line.Any(position => !gates.ContainsKey(position))).Count();
        this.Stage = stage;
        var target = this.Stage < this.HallPost ? this.ChooseTargetGate(this.Field.GateLines[this.Stage], gates) : null;
        var orders = this._orders.Where(order => !order.IsEscort).ToList();
        foreach (var order in orders.Where(order => !order.IsAttacker))
        {
            order.Task = this.GetDefenderTask(order, target);
        }

        if (!this.IsFighting)
        {
            // The attackers wait where they arrived.
            return;
        }

        this.MoveCamps(target?.Position ?? this.Field.GateLines[^1].First(position => !gates.ContainsKey(position)), target is null);
        var attackers = new List<BotSiegeOrder>();
        foreach (var order in orders.Where(order => order.IsAttacker))
        {
            if (order.Bot.IsAlive && ReferenceEquals(order.Bot.CurrentMap, this.Map))
            {
                attackers.Add(order);
            }
            else
            {
                order.Task = null;
            }
        }

        var inHall = attackers.Where(order => this.Field.IsInHall(order.Bot.Position)).ToList();
        this.AssignKeyPlaces(inHall, now);
        foreach (var order in attackers)
        {
            order.Task = inHall.Contains(order) ? this.GetAttackerTaskInHall(order) : this.GetAttackerTaskOutside(order, target);
        }
    }

    private static bool IsHuman(Player player) => player is not OfflinePlayer;

    private static bool IsAttackingSide(CastleSiegeJoinSide side) => side is not (CastleSiegeJoinSide.None or CastleSiegeJoinSide.Defense);

    /// <summary>
    /// Lets both sides respawn at similar distances to the gate which they fight for. Without it, one side would have to
    /// walk through the whole valley each time, while the other one is back at once. When the last gate is broken, they
    /// change sides: the attackers respawn behind it, and the defenders in front of it. Otherwise, the defenders would
    /// hold the passage of the gate, and hardly any attacker would get into the hall.
    /// </summary>
    private void MoveCamps(Point gate, bool isBroken)
    {
        if (this._camps == (gate, isBroken))
        {
            return;
        }

        this._camps = (gate, isBroken);
        this.Battle.AttackRespawnGate = this.Field.GetCamp(gate, !isBroken, isBroken ? CampDistanceForHall : AttackersCampDistance);
        this.Battle.DefenseRespawnGate = this.Field.GetCamp(gate, isBroken, isBroken ? CampDistanceForHall : DefendersCampDistance);
    }

    /// <summary>
    /// Chooses the gate which all attackers break: the one with the least health, and as long as nobody
    /// hit one, the closest one to the player who leads the attack.
    /// </summary>
    private CastleSiegeGate? ChooseTargetGate(IReadOnlyList<Point> line, Dictionary<Point, CastleSiegeGate> gates)
    {
        var leader = this.Context.GetSiegePlayers()
            .Where(player => IsHuman(player) && this.IsAttacker(player))
            .Select(player => (Point?)player.Position)
            .FirstOrDefault();
        return line
            .Where(gates.ContainsKey)
            .Select(position => gates[position])
            .OrderBy(gate => gate.Health)
            .ThenBy(gate => leader is { } position ? gate.Position.EuclideanDistanceTo(position) : 0)
            .FirstOrDefault();
    }

    private BotSiegeTask GetDefenderTask(BotSiegeOrder order, CastleSiegeGate? target)
    {
        var bot = order.Bot;
        if (!bot.IsAlive)
        {
            // From now on, it defends the line which is under attack: the way to its post is closed.
            order.Post = 0;
            order.IsDeploying = false;
        }

        var post = Math.Max(order.Post, this.Stage);
        if (post < this.HallPost)
        {
            var line = this.Field.GateLines[post];
            var gate = post == this.Stage && target is not null ? target.Position : line[order.Index % line.Count];
            var isOutside = !order.IsDeploying && this.Field.IsOutside(bot.Position, gate);
            var (minimum, maximum) = order.HitsOverGate ? (3, 5) : (5, 8);
            return new BotSiegeTask(this.Field.GetPlaceAtGate(gate, isOutside, minimum, maximum, order.Index));
        }

        if (!order.IsDeploying && !this.Field.IsInHall(bot.Position))
        {
            return new BotSiegeTask(this.Field.EntrancePlace, Entrance: this.Field.HallEntrance);
        }

        // One stands on each switch, so that the attackers have to get rid of it first, and the others around the switches and the crown.
        return order.Index < this.Field.Switches.Count
            ? new BotSiegeTask(this.Field.GetPlaceInHall(this.Field.Switches[order.Index], 0, 1, 0), true)
            : new BotSiegeTask(this.Field.GetPlaceInHall(this.GetHallPlace(order.Index), 2, 4, order.Index));
    }

    private BotSiegeTask GetAttackerTaskOutside(BotSiegeOrder order, CastleSiegeGate? target)
    {
        if (target is null)
        {
            return new BotSiegeTask(this.Field.EntrancePlace, Entrance: this.Field.HallEntrance);
        }

        // Those with a high range have to be close, too. Otherwise they couldn't hit the defenders behind the gate, who hit everybody in front of it.
        return new BotSiegeTask(this.Field.GetPlaceAtGate(target.Position, true, 1, Math.Min((int)order.StructureRange, MaximumGateDistance), order.Index), Structure: target);
    }

    private BotSiegeTask GetAttackerTaskInHall(BotSiegeOrder order)
    {
        if (ReferenceEquals(order.Bot, this._crownTaker))
        {
            return new BotSiegeTask(this.Field.GetPlaceInHall(this.Field.Crown, 0, 1, 0), true);
        }

        var index = Array.IndexOf(this._switchHolders, order.Bot);
        return index >= 0
            ? new BotSiegeTask(this.Field.GetPlaceInHall(this.Field.Switches[index], 0, 1, 0), true)
            : new BotSiegeTask(this.Field.GetPlaceInHall(this.GetHallPlace(order.Index), 2, 4, order.Index));
    }

    private Point GetHallPlace(int index) => (index % 3) switch
    {
        0 => this.Field.Switches[0],
        1 => this.Field.Switches[1],
        _ => this.Field.Crown,
    };

    /// <summary>
    /// Decides which attackers hold the switches and, if no player does it, take the crown.
    /// </summary>
    private void AssignKeyPlaces(IReadOnlyList<BotSiegeOrder> attackersInHall, DateTime now)
    {
        var bots = attackersInHall.Select(order => order.Bot).ToList();
        var players = this.Context.GetSiegePlayers().Where(player => IsHuman(player) && this.IsAttacker(player)).ToList();
        for (var i = 0; i < this._switchHolders.Length; i++)
        {
            if (this.Context.SwitchUsers[i] is { } user && players.Contains(user))
            {
                // A player holds it already.
                this._switchHolders[i] = null;
            }
            else if (this._switchHolders[i] is not { } holder || !bots.Contains(holder))
            {
                this._switchHolders[i] = bots
                    .Where(bot => !this._switchHolders.Contains(bot) && !ReferenceEquals(bot, this._crownTaker))
                    .MinBy(bot => BotSiegeField.GetDistance(bot.Position, this.Field.Switches[i]));
            }
            else
            {
                // The holder stays there.
            }
        }

        if (this._ownerGuildId != this.Context.MiddleOwnerGuildId)
        {
            // The castle was taken, and the battle goes on with other attackers.
            this._ownerGuildId = this.Context.MiddleOwnerGuildId;
            this._switchesTakenUtc = null;
        }

        // The players have their chance once. If it began anew each time when the attackers in the hall died, nobody might ever take the crown.
        if (this.AreSwitchesTaken)
        {
            this._switchesTakenUtc ??= now;
        }

        if (this._crownTaker is { } taker && !bots.Contains(taker))
        {
            this._crownTaker = null;
        }

        var isPlayerAtCrown = players.Any(player => player.IsAlive && BotSiegeField.GetDistance(player.Position, this.Field.Crown) <= CrownRange);
        var patience = players.Count > 0 ? CrownPatience : TimeSpan.Zero;
        if (isPlayerAtCrown || bots.Count < MinimumCrownTeam || this._switchesTakenUtc is not { } takenUtc || now - takenUtc < patience)
        {
            this._crownTaker = null;
            return;
        }

        this._crownTaker ??= bots
            .Where(bot => !this._switchHolders.Contains(bot))
            .OrderByDescending(bot => bot.GuildStatus?.Position == GuildPosition.GuildMaster)
            .ThenByDescending(bot => bot.Level)
            .FirstOrDefault();
    }

    private bool IsAttacker(Player player) => IsAttackingSide(this.Context.GetPlayerJoinSide(player));

    private bool HoldsKeyPlace(Player player)
        => ReferenceEquals(player, this.Context.CrownUser) || this.Context.SwitchUsers.Contains(player);
}
