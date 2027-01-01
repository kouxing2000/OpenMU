// <copyright file="BotFight.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

using System.Runtime.CompilerServices;
using MUnique.OpenMU.GameLogic.Offline;

/// <summary>
/// The bots which fight against a player and its party in the open world, when both sides should be equal in number
/// (see <see cref="BotConfiguration.EqualFights"/>). There are never more of them than members of the party. The
/// first one which is attacked calls its own party, or else the bots around it. All others stay out of the fight, even
/// if an area skill hits them.
/// </summary>
internal sealed class BotFight
{
    /// <summary>
    /// How far away the bots may be which come to help. They have to see the opponents.
    /// </summary>
    private const int CallRange = 12;

    /// <summary>
    /// How long a bot takes part without hitting or being hit.
    /// </summary>
    private static readonly TimeSpan InactivityTimeout = TimeSpan.FromSeconds(20);

    /// <summary>
    /// How often the targets of the bots are updated during the fight.
    /// </summary>
    private static readonly TimeSpan UpdateInterval = TimeSpan.FromSeconds(1);

    private static readonly ConditionalWeakTable<object, BotFight> Fights = new();

    private readonly Dictionary<OfflinePlayer, DateTime> _fighters = new();
    private readonly object _lock = new();
    private readonly ILogger _logger;
    private DateTime _nextUpdateUtc;

    private BotFight(ILogger logger)
    {
        this._logger = logger;
    }

    /// <summary>
    /// Determines whether such a fight is possible between the two: one belongs to the side of a player, the other is
    /// a bot of a rival guild without a player.
    /// </summary>
    /// <param name="first">The first one.</param>
    /// <param name="second">The second one.</param>
    /// <returns><c>true</c>, if the numbers should be equal in their fight.</returns>
    public static bool IsApplicable(Player first, Player second)
        => BotFeaturePlugIn.GetConfiguration(first.GameContext)?.EqualFights == true
           && IsOnSideOfPlayer(first) != IsOnSideOfPlayer(second)
           && IsFree(first)
           && IsFree(second)
           && BotPvpRules.AreRivals(first, second);

    /// <summary>
    /// Notes that one of them hit the other one.
    /// </summary>
    /// <param name="first">The first one.</param>
    /// <param name="second">The second one.</param>
    /// <param name="now">The current time.</param>
    /// <returns><c>true</c>, if the bot of the other side takes part in the fight; <c>false</c>, if it has to stay out of it.</returns>
    public static bool RegisterHit(Player first, Player second, DateTime now)
    {
        var (member, other) = IsOnSideOfPlayer(first) ? (first, second) : (second, first);
        return other is OfflinePlayer bot
               && Fights.GetValue((object?)member.Party ?? member, _ => new BotFight(member.GameContext.LoggerFactory.CreateLogger<BotFight>())).RegisterHit(bot, member, now);
    }

    /// <summary>
    /// Determines whether the bot could take part in a fight against the player, so that it doesn't have to start
    /// it with a hit for which there is no room.
    /// </summary>
    /// <param name="bot">The bot.</param>
    /// <param name="opponent">The player.</param>
    /// <param name="now">The current time.</param>
    /// <returns><c>true</c>, if it's fighting already or may join the fight.</returns>
    public static bool HasRoomFor(OfflinePlayer bot, Player opponent, DateTime now)
    {
        if (!IsApplicable(opponent, bot) || !Fights.TryGetValue((object?)opponent.Party ?? opponent, out var fight))
        {
            return true;
        }

        lock (fight._lock)
        {
            var others = fight._fighters.Count(fighter => !ReferenceEquals(fighter.Key, bot)
                                                          && now - fighter.Value < InactivityTimeout
                                                          && fighter.Key.IsAlive
                                                          && ReferenceEquals(fighter.Key.CurrentMap, opponent.CurrentMap));
            return others < GetTeam(opponent).Count;
        }
    }

    /// <summary>
    /// Determines whether the bot takes part in a fight against a player.
    /// </summary>
    /// <param name="bot">The bot.</param>
    /// <param name="now">The current time.</param>
    /// <returns><c>true</c>, if it's fighting.</returns>
    public static bool IsFighting(OfflinePlayer bot, DateTime now)
    {
        foreach (var (_, fight) in Fights)
        {
            lock (fight._lock)
            {
                if (fight._fighters.TryGetValue(bot, out var lastHit) && now - lastHit < InactivityTimeout)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool IsOnSideOfPlayer(Player player) => player is not OfflinePlayer || BotPartyHandler.HasHumanCompanion(player);

    /// <summary>
    /// The fights in events, wars and sieges have their own rules.
    /// </summary>
    private static bool IsFree(Player player)
        => player.CurrentMiniGame is null
           && player.GuildWarContext is null
           && player.DuelRoom is null
           && player is not OfflinePlayer { SiegeOrder: not null };

    private static List<Player> GetTeam(Player member)
        => (member.Party?.PartyList.OfType<Player>() ?? [member])
            .Where(other => other.IsAlive && ReferenceEquals(other.CurrentMap, member.CurrentMap))
            .ToList();

    private bool RegisterHit(OfflinePlayer bot, Player member, DateTime now)
    {
        lock (this._lock)
        {
            foreach (var (fighter, lastHit) in this._fighters.ToList())
            {
                if (now - lastHit >= InactivityTimeout || !fighter.IsAlive || !ReferenceEquals(fighter.CurrentMap, member.CurrentMap))
                {
                    this._fighters.Remove(fighter);
                    fighter.ForgetAggressor();
                }
            }

            var team = GetTeam(member);
            if (!this._fighters.ContainsKey(bot))
            {
                // The bots at the side of the player only fight against those who fight already.
                if (this._fighters.Count >= team.Count || member is OfflinePlayer || !bot.IsAlive)
                {
                    bot.ForgetAggressor();
                    return false;
                }

                if (this._fighters.Count == 0)
                {
                    this.CallOthers(bot, member, team, now);
                }

                this._fighters[bot] = now;
                this._logger.LogDebug("{Team} against {Fighters}.", string.Join(", ", team.Select(other => other.Name)), string.Join(", ", this._fighters.Keys.Select(fighter => fighter.Name)));
            }

            this._fighters[bot] = now;
            if (now >= this._nextUpdateUtc)
            {
                this._nextUpdateUtc = now + UpdateInterval;
                this.UpdateTargets(team);
            }

            return true;
        }
    }

    /// <summary>
    /// Calls as many other bots as the player has members in its party, one for each of them.
    /// </summary>
    private void CallOthers(OfflinePlayer bot, Player player, IReadOnlyCollection<Player> team, DateTime now)
    {
        var party = bot.Party?.PartyList.OfType<OfflinePlayer>().ToList() ?? [];
        var others = party
            .Concat(bot.CurrentMap?.GetAttackablesInRange(bot.Position, CallRange).OfType<OfflinePlayer>() ?? [])
            .Distinct()
            .Where(other => !ReferenceEquals(other, bot)
                            && other.Account?.IsBot == true
                            && ReferenceEquals(other.CurrentMap, bot.CurrentMap)
                            && BotPartyHandler.IsAvailable(other)
                            && BotPvpRules.AreRivals(other, player))
            .OrderByDescending(party.Contains)
            .ThenByDescending(other => other.Party is null)
            .ThenBy(other => other.GetDistanceTo(bot));
        foreach (var (other, target) in others.Zip(team.Where(member => !ReferenceEquals(member, player))))
        {
            this._fighters[other] = now;
            other.RegisterAggressor(target);
        }
    }

    /// <summary>
    /// Keeps the bots in the fight as long as it lasts. When an opponent died, the next one is attacked.
    /// </summary>
    private void UpdateTargets(IReadOnlyCollection<Player> team)
    {
        foreach (var fighter in this._fighters.Keys)
        {
            var target = fighter.RecentAggressor is { } aggressor && team.Contains(aggressor)
                ? aggressor
                : team.MinBy(member => member.GetDistanceTo(fighter));
            if (target is not null)
            {
                fighter.RegisterAggressor(target);
            }
        }
    }
}
