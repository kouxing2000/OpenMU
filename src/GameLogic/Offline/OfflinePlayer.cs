// <copyright file="OfflinePlayer.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Offline;

using MUnique.OpenMU.DataModel.Configuration;
using MUnique.OpenMU.DataModel.Entities;
using MUnique.OpenMU.GameLogic.MuHelper;
using MUnique.OpenMU.GameLogic.Views;
using MUnique.OpenMU.Pathfinding;
using MUnique.OpenMU.PlugIns;

/// <summary>
/// An offline player that continues leveling after the real client disconnects.
/// </summary>
public class OfflinePlayer : Player
{
    /// <summary>
    /// A player who killed this bot this many times gets no further revenge: walking back again and again
    /// into the same lost fight would just be a death loop feeding the killer free kills.
    /// </summary>
    internal const int RepeatedKillThreshold = 4;

    /// <summary>
    /// How long an attack by a player stays "hot" as a self-defense target, counted from the LAST hit
    /// (every attack refreshes it). Long enough to hold a grudge: an attacker who breaks off and comes
    /// back within this window stays the bot's priority target instead of being forgiven after
    /// seconds - whether it may actually be struck is decided per attack by <see cref="Bots.BotPvpRules"/>.
    /// </summary>
    private static readonly TimeSpan AggressionMemory = TimeSpan.FromMinutes(5);

    /// <summary>
    /// How long a revenge lasts after the respawn: the way back, the search for the killer, and the fight.
    /// </summary>
    private static readonly TimeSpan RevengeDuration = TimeSpan.FromMinutes(5);

    /// <summary>
    /// How long the bot keeps away from hunting grounds near its death site after the same player
    /// killed it repeatedly (see <see cref="RepeatedKillThreshold"/>).
    /// </summary>
    private static readonly TimeSpan DeathSiteAvoidanceDuration = TimeSpan.FromMinutes(10);

    /// <summary>
    /// How long a death counts toward <see cref="RepeatedKillThreshold"/>. A kill by a player the bot
    /// has not seen for this long counts as a fresh grudge again, not as a repeated one.
    /// </summary>
    private static readonly TimeSpan DeathCountMemory = TimeSpan.FromMinutes(30);

    /// <summary>
    /// How often each (human) player killed this bot recently, keyed by character name. Written by the
    /// death plugin and read by the AI ticks, hence concurrent.
    /// </summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, DeathRecord> _deathsByKiller = new();

    private OfflinePlayerMuHelper? _intelligence;
    private Task? _intelligenceDisposeTask;

    /// <summary>
    /// The player who most recently attacked this bot, with the time of that attack. Written from the
    /// attack path and read from the AI tick; immutable and written atomically (a single reference
    /// store), so the two can access it without a lock and without a torn <see cref="DateTime"/> read.
    /// </summary>
    private volatile Aggression? _aggression;

    /// <summary>
    /// The last hit of a player against this bot, see <see cref="WasHitRecentlyBy"/>.
    /// </summary>
    private volatile Aggression? _lastPlayerHit;

    /// <summary>
    /// The pending (not yet armed, <see cref="Bots.BotRevenge.ExpiresAtUtc"/> is null) or armed revenge.
    /// The state object is immutable and the field is written atomically, so the death plugin and the
    /// AI ticks can access it without a lock.
    /// </summary>
    private volatile Bots.BotRevenge? _revenge;

    /// <summary>See <see cref="TryGetDeathSiteToAvoid"/>; immutable and written atomically, like <see cref="_revenge"/>.</summary>
    private volatile DeathSite? _deathSiteToAvoid;

    /// <summary>
    /// Initializes a new instance of the <see cref="OfflinePlayer"/> class.
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    public OfflinePlayer(IGameContext gameContext)
        : base(gameContext)
    {
    }

    /// <summary>
    /// Gets the login name this offline player belongs to.
    /// </summary>
    public string? AccountLoginName => this.Account?.LoginName;

    /// <summary>
    /// Gets the start timestamp of the offline session.
    /// </summary>
    public DateTime StartTimestamp { get; internal set; }

    /// <summary>
    /// Gets or sets the position the intelligence hunts around. For a plain offline player this is
    /// the spawn position and never changes. Bots update it to roam between hunting grounds.
    /// </summary>
    public Point HuntingOrigin { get; set; }

    /// <summary>
    /// Gets a value indicating whether the player should keep playing after dying and respawning.
    /// A normal offline session ends on death; bots override this to keep running forever.
    /// </summary>
    public virtual bool RespawnAndContinue => false;

    /// <summary>
    /// Gets actions queued from outside the AI tick (e.g. skill learning on level-up), which the
    /// <see cref="OfflinePlayerMuHelper"/> drains at the start of each tick. This serializes such
    /// mutations with the combat handler, so e.g. the skill list is never modified while combat is
    /// enumerating it.
    /// </summary>
    internal System.Collections.Concurrent.ConcurrentQueue<Func<ValueTask>> PendingBotActions { get; } = new();

    /// <summary>
    /// Gets the player who most recently attacked this bot (self-defense target), if the aggression
    /// is recent enough and the aggressor is still a viable target.
    /// </summary>
    internal Player? RecentAggressor
    {
        get
        {
            if (this._aggression is { } aggression
                && DateTime.UtcNow - aggression.AtUtc <= AggressionMemory
                && aggression.Aggressor.IsAlive
                && !aggression.Aggressor.IsAtSafezone())
            {
                return aggression.Aggressor;
            }

            return null;
        }
    }

    /// <summary>
    /// Gets or sets the pending party invitation from a player, scheduled by
    /// <see cref="Bots.BotPartyHandler"/> and executed with a human-like delay in the bot's tick.
    /// </summary>
    internal Bots.PendingPartyInvite? PendingPartyInvite { get; set; }

    /// <summary>
    /// Gets or sets the hunting ground or target this bot has claimed, or <c>null</c> if it has none.
    /// Maintained by <see cref="Bots.BotNavigator"/>; independent bots use it to avoid farming each
    /// other's spot. The claim survives short errands such as shopping, so the bot can return to it.
    /// </summary>
    internal Bots.HuntingSpot? HuntingSpot { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the bot is currently on a shopping trip (walking to
    /// or trading with a merchant), maintained by <see cref="Bots.BotNavigator"/>. While on an errand
    /// the bot declines party invitations, like a busy player would.
    /// </summary>
    internal bool IsOnShoppingTrip { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the bot is currently walking to a buff NPC to claim the
    /// free buff it offers (e.g. the Elf Soldier), maintained by <see cref="Bots.BotNavigator"/>.
    /// While on an errand the bot declines party invitations, like a busy player would.
    /// </summary>
    internal bool IsOnBuffTrip { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the bot is currently on its way to the chaos machine to
    /// upgrade a piece of its gear, maintained by <see cref="Bots.BotNavigator"/>. Like the other
    /// errands, it makes the bot decline party invitations meanwhile.
    /// </summary>
    internal bool IsOnChaosMachineTrip { get; set; }

    /// <summary>
    /// Gets or sets the meeting point at which the bot waits for players after announcing an opened
    /// event, set by <see cref="Bots.BotChatPlugIn"/> and carried out by <see cref="Bots.BotNavigator"/>.
    /// Unlike an errand, it does not make the bot decline party invitations - being invited is what
    /// it waits for.
    /// </summary>
    internal Bots.BotEventMeeting? EventMeeting { get; set; }

    /// <summary>
    /// Gets or sets the shift on the market during which the bot sells the goods of its personal store,
    /// set by <see cref="Bots.BotMerchantPlugIn"/> and carried out by <see cref="Bots.BotNavigator"/>.
    /// Like an errand, it makes the bot decline party invitations meanwhile.
    /// </summary>
    internal Bots.BotMarketShift? MarketShift { get; set; }

    /// <summary>
    /// Gets or sets the battle of a guild war in which the bot fights, set by
    /// <see cref="Bots.BotGuildWarHandler"/> and carried out by <see cref="Bots.BotNavigator"/>.
    /// </summary>
    internal Bots.BotBattle? Battle { get; set; }

    /// <summary>
    /// Gets or sets the soccer match in which the bot plays, set by <see cref="Bots.BotSoccerHandler"/> and
    /// carried out by <see cref="Bots.BotNavigator"/>.
    /// </summary>
    internal Bots.BotSoccerMatch? SoccerMatch { get; set; }

    /// <summary>
    /// Gets or sets the order to take part in a castle siege, set by <see cref="Bots.BotSiegeHandler"/> and
    /// carried out by <see cref="Bots.BotNavigator"/> and the combat handler.
    /// </summary>
    internal Bots.BotSiegeOrder? SiegeOrder { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the bot belongs to the team of the player who leads its party,
    /// set by <see cref="Bots.BotTeamHandler"/>. It follows the player everywhere then, see
    /// <see cref="Bots.BotNavigator"/>.
    /// </summary>
    internal bool IsTeamMember { get; set; }

    /// <summary>
    /// Gets or sets the mount which the bot took off to enter an event which doesn't allow it.
    /// It mounts again when it's back, see <see cref="Bots.BotMiniGameHandler"/>.
    /// </summary>
    internal Item? StowedMount { get; set; }

    /// <summary>
    /// Gets or sets the event in which the bot has something else to do than to fight, e.g. to carry the relic of the
    /// Illusion Temple, see <see cref="Bots.BotTempleHandler"/>.
    /// </summary>
    internal MiniGames.MiniGameContext? ErrandInEvent { get; set; }

    /// <summary>
    /// Gets a value indicating whether the bot has something else to do in its current event than to fight.
    /// </summary>
    internal bool IsOnEventErrand => this.ErrandInEvent is { } miniGame && ReferenceEquals(miniGame, this.CurrentMiniGame);

    /// <summary>
    /// Gets or sets the name of the character to whose regular team the bot belongs, or <c>null</c> if it belongs
    /// to nobody, see <see cref="Bots.BotRegularTeam"/>.
    /// </summary>
    internal string? RegularLeaderName { get; set; }

    /// <summary>
    /// Gets or sets the name of the character which sent the bot away from its regular team, so that it gets
    /// somebody else at the next call.
    /// </summary>
    internal string? FormerRegularLeaderName { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the bot just joined the regular team of a player, and still has to get the
    /// gear for its level, see <see cref="Bots.BotOutfitter.SupplyAsync"/>.
    /// </summary>
    internal bool IsNewRegular { get; set; }

    /// <summary>
    /// Gets the least range in which the bot looks for monsters, no matter what its settings say.
    /// </summary>
    internal byte MinimumHuntingRange => this.IsTeamMember ? (byte)Bots.BotMuHelperSettings.TeamHuntingRange : (byte)0;

    /// <summary>
    /// Gets or sets the order to stay around a player, given by <see cref="Bots.BotGatheringHandler"/>
    /// and carried out by <see cref="Bots.BotNavigator"/>.
    /// </summary>
    internal Bots.BotGathering? Gathering { get; set; }

    /// <summary>
    /// Gets or sets the map on which the bot keeps a player company, so that it doesn't look for a better one there,
    /// see <see cref="Bots.BotPopulation"/>.
    /// </summary>
    internal GameMapDefinition? GuestOnMap { get; set; }

    /// <summary>
    /// Gets the answers which the bot is going to give as a guild master, see <see cref="Bots.BotGuildAnswerHandler"/>.
    /// </summary>
    internal System.Collections.Concurrent.ConcurrentQueue<Bots.PendingGuildAnswer> PendingGuildAnswers { get; } = new();

    /// <summary>
    /// Gets or sets the earliest time at which the bot may start its next market shift.
    /// </summary>
    internal DateTime NextMarketShiftUtc { get; set; }

    /// <summary>
    /// Gets a value indicating whether a revenge against a player killer is pending or armed - the
    /// bot has unfinished business and is in no mood to group up.
    /// </summary>
    internal bool HasRevengeIntent => this._revenge is not null;

    /// <summary>
    /// Gets or sets the time the character last struck something. It is the only honest answer to
    /// "is this map paying off": whatever keeps a bot from fighting - monsters it may not engage,
    /// grounds another bot empties first, a map its level opened but its body cannot handle - the
    /// symptom is the same, and so is the remedy (see <see cref="Bots.BotNavigator"/>: move to easier
    /// ground rather than walk between hunting grounds forever).
    /// </summary>
    internal DateTime LastAttackUtc { get; set; } = DateTime.UtcNow;

    /// <summary>
    /// Initializes the offline player by loading the account fresh from the database.
    /// </summary>
    /// <param name="loginName">The account login name.</param>
    /// <param name="characterName">The character name to continue with.</param>
    /// <returns><c>true</c> if successfully started.</returns>
    public async ValueTask<bool> InitializeAsync(string loginName, string characterName)
    {
        try
        {
            this.StartTimestamp = DateTime.UtcNow;

            var account = await this.PersistenceContext.GetAccountByLoginNameAsync(loginName).ConfigureAwait(false);
            if (account is null)
            {
                this.Logger.LogError("Failed to load account {LoginName} for offline session.", loginName);
                return false;
            }

            var character = account.Characters?.FirstOrDefault(c => c.Name == characterName);
            if (character is null)
            {
                this.Logger.LogError("Character {CharacterName} not found in account {LoginName}.", characterName, loginName);
                return false;
            }

            this.OnCharacterLoaded(character);
            this.Account = account;

            await this.AdvanceToCharacterSelectionStateAsync().ConfigureAwait(false);

            await this.SetupCharacterAsync(character).ConfigureAwait(false);

            await this.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);

            this.HuntingOrigin = this.Position;

            this.StartIntelligence();

            this.Logger.LogDebug(
                "Offline player started for character {CharacterName} on map {Map} at {Position}.",
                character.Name,
                character.CurrentMap?.Name,
                this.Position);

            return true;
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Failed to initialize offline player for {LoginName}.", loginName);
            return false;
        }
    }

    /// <summary>
    /// Stops the offline player and removes it from the world.
    /// </summary>
    public virtual async ValueTask StopAsync()
    {
        await this.DisconnectAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Registers a player who attacked this bot, so the combat AI can defend itself, or who fights against
    /// the player of its team, so that it helps.
    /// </summary>
    /// <param name="aggressor">The player who attacked this bot or its team.</param>
    internal void RegisterAggressor(Player aggressor)
    {
        this._aggression = new Aggression(aggressor, DateTime.UtcNow);
        this._lastPlayerHit = this._aggression;
    }

    /// <summary>
    /// Forgets the player who attacked this bot, so that it stays out of the fight.
    /// </summary>
    internal void ForgetAggressor()
    {
        this._aggression = null;
        this._lastPlayerHit = null;
    }

    /// <summary>
    /// Determines whether the player hit this bot, or fought against its team, within the given time. Unlike
    /// the <see cref="RecentAggressor"/>, a pending revenge doesn't count: the bot has the right to defend
    /// itself, but not to start the next fight.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="period">The time.</param>
    /// <returns><c>true</c>, if the player fought against this bot recently; otherwise, <c>false</c>.</returns>
    internal bool WasHitRecentlyBy(Player player, TimeSpan period)
        => this._lastPlayerHit is { } hit && ReferenceEquals(hit.Aggressor, player) && DateTime.UtcNow - hit.AtUtc <= period;

    /// <summary>
    /// Gets how often the player killed this bot recently (within the memory of the revenge logic).
    /// </summary>
    /// <param name="killer">The killing player.</param>
    /// <returns>The number of recent deaths by this player; 0 when none is remembered.</returns>
    internal int GetRecentDeathCount(Player killer)
        => this._deathsByKiller.TryGetValue(killer.Name, out var record) && DateTime.UtcNow - record.LastDeathUtc <= DeathCountMemory
            ? record.Count
            : 0;

    /// <summary>
    /// Registers that a (human) player killed this bot. The first kills make a revenge pending: after
    /// respawning, the bot goes back to the place of its death (driven by the <see cref="Bots.BotNavigator"/>),
    /// looks for the killer and attacks him. When the same player killed it too often
    /// (see <see cref="RepeatedKillThreshold"/>), it gives up instead, and avoids hunting grounds near the
    /// death site for a while.
    /// </summary>
    /// <param name="killer">The player who killed this bot.</param>
    internal void RegisterDeathByPlayer(Player killer)
    {
        if (this.CurrentMap?.Definition is not { } deathMap)
        {
            return;
        }

        var now = DateTime.UtcNow;
        var deathPosition = this.Position;
        var record = this._deathsByKiller.AddOrUpdate(
            killer.Name,
            _ => new DeathRecord(1, now),
            (_, existing) => now - existing.LastDeathUtc > DeathCountMemory
                ? new DeathRecord(1, now)
                : new DeathRecord(existing.Count + 1, now));

        if (record.Count >= RepeatedKillThreshold)
        {
            this._revenge = null;
            this._deathSiteToAvoid = new DeathSite(deathPosition, deathMap, now + DeathSiteAvoidanceDuration);
            this.Logger.LogInformation(
                "Bot '{Name}' was killed by '{Killer}' again; giving up on revenge and avoiding the area around {Position} for a while.",
                this.Name,
                killer.Name,
                deathPosition);
            return;
        }

        this._revenge = new Bots.BotRevenge(killer, deathPosition, deathMap, null);
    }

    /// <summary>
    /// Arms a pending revenge once the bot respawned, called by the <see cref="OfflinePlayerMuHelper"/>
    /// when a bot resumes after death. The revenge gets its time-to-live. Earlier fights are forgotten: the
    /// <see cref="Bots.BotNavigator"/> lets the bot attack once it meets the killer.
    /// </summary>
    internal void ArmRevengeAfterRespawn()
    {
        if (this._revenge is not { ExpiresAtUtc: null } revenge)
        {
            return;
        }

        this._revenge = revenge with { ExpiresAtUtc = DateTime.UtcNow + RevengeDuration };
        this.ForgetAggressor();
        this.Logger.LogInformation("Bot '{Name}' returns to avenge its death against '{Killer}'.", this.Name, revenge.Killer.Name);
    }

    /// <summary>
    /// Gets the armed, still running revenge. It ends when its time ran out, when the killer died, or when he
    /// left the map or the game.
    /// </summary>
    /// <returns>The revenge, or <c>null</c> if there is none.</returns>
    internal Bots.BotRevenge? GetRunningRevenge()
    {
        if (this._revenge is not { ExpiresAtUtc: { } expiresAt } revenge)
        {
            return null;
        }

        if (DateTime.UtcNow > expiresAt)
        {
            this.ExpireRevenge("it timed out");
            return null;
        }

        if (!revenge.Killer.IsConnected || revenge.Killer.SelectedCharacter is null)
        {
            this.ExpireRevenge("the killer left the game");
            return null;
        }

        if (!revenge.Killer.IsAlive)
        {
            this.ExpireRevenge("the killer is dead");
            return null;
        }

        if (revenge.Killer.CurrentMap is { } map && !object.Equals(map.Definition, revenge.DeathMap))
        {
            this.ExpireRevenge("the killer left the map");
            return null;
        }

        return revenge;
    }

    /// <summary>
    /// Ends an active revenge, so that the bot returns to its normal routine. If the killer strikes again,
    /// it still defends itself.
    /// </summary>
    /// <param name="reason">Why the revenge ended, for the log.</param>
    internal void ExpireRevenge(string reason)
    {
        if (this._revenge is { } revenge)
        {
            this._revenge = null;
            this.Logger.LogInformation("Bot '{Name}' revenge against '{Killer}' ended: {Reason}.", this.Name, revenge.Killer.Name, reason);
        }
    }

    /// <summary>
    /// Gets the death site the bot should keep away from when picking a hunting ground - set after the
    /// same player killed it repeatedly, so it stops walking back into the same lost fight.
    /// </summary>
    /// <param name="currentMap">The map the bot is currently on.</param>
    /// <param name="deathSite">The place of the repeated deaths.</param>
    /// <returns><c>true</c> if an avoidance is active on the given map and <paramref name="deathSite"/> was set.</returns>
    internal bool TryGetDeathSiteToAvoid(GameMapDefinition currentMap, out Point deathSite)
    {
        deathSite = default;
        if (this._deathSiteToAvoid is not { } site
            || DateTime.UtcNow > site.AvoidUntilUtc
            || !object.Equals(currentMap, site.Map))
        {
            return false;
        }

        deathSite = site.Position;
        return true;
    }

    /// <summary>
    /// Executes and removes all queued <see cref="PendingBotActions"/>.
    /// </summary>
    internal async ValueTask DrainPendingBotActionsAsync()
    {
        while (this.PendingBotActions.TryDequeue(out var action))
        {
            try
            {
                await action().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                this.Logger.LogError(ex, "Queued bot action failed for {Account}.", this.AccountLoginName);
            }
        }
    }

    /// <summary>
    /// Called when the character was loaded, before it enters the world. Does nothing here - a bot uses it to
    /// enter at another place.
    /// </summary>
    /// <param name="character">The character.</param>
    internal virtual void OnCharacterLoaded(Character character)
    {
        // Nothing to do for a plain offline player.
    }

    /// <summary>
    /// Called when an AI tick of this player finished without an exception. Does nothing here - a bot
    /// uses it to forget earlier failures (see <see cref="Bots.BotPlayer"/>).
    /// </summary>
    internal virtual void OnAiTickSucceeded()
    {
        // Nothing to do for a plain offline player.
    }

    /// <summary>
    /// Called when an AI tick of this player threw. Does nothing here, so the human offline mode keeps
    /// behaving exactly as before; a bot counts the failures and asks for a restart when they don't stop
    /// (see <see cref="Bots.BotPlayer"/>).
    /// </summary>
    internal virtual void OnAiTickFailed()
    {
        // Nothing to do for a plain offline player.
    }

    /// <inheritdoc />
    protected override async ValueTask InternalDisconnectAsync()
    {
        if (this._intelligence is { } intelligence)
        {
            this._intelligence = null;
            this._intelligenceDisposeTask = Task.Run(async () =>
            {
                try
                {
                    await intelligence.DisposeAsync().ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    this.Logger.LogError(ex, "Error disposing intelligence for offline player {AccountLoginName}.", this.AccountLoginName);
                }
            });
        }

        await base.InternalDisconnectAsync().ConfigureAwait(false);
    }

    /// <inheritdoc />
    protected override async ValueTask DisposeAsyncCore()
    {
        if (this._intelligenceDisposeTask is { } disposeTask)
        {
            await disposeTask.ConfigureAwait(false);
        }

        await base.DisposeAsyncCore().ConfigureAwait(false);
    }

    /// <inheritdoc />
    protected override ICustomPlugInContainer<IViewPlugIn> CreateViewPlugInContainer()
        => new OfflineViewPlugInContainer(this);

    /// <summary>
    /// Starts the intelligence which drives this offline player. Overridden by bots to also run navigation.
    /// </summary>
    protected virtual void StartIntelligence()
    {
        this._intelligence = new OfflinePlayerMuHelper(this);
        this._intelligence.Start();
    }

    private async ValueTask AdvanceToCharacterSelectionStateAsync()
    {
        // Advance state to allow the intelligence to perform actions.
        await this.PlayerState.TryAdvanceToAsync(GameLogic.PlayerState.LoginScreen).ConfigureAwait(false);
        await this.PlayerState.TryAdvanceToAsync(GameLogic.PlayerState.Authenticated).ConfigureAwait(false);
        await this.PlayerState.TryAdvanceToAsync(GameLogic.PlayerState.CharacterSelection).ConfigureAwait(false);
    }

    private async ValueTask SetupCharacterAsync(Character character)
    {
        await this.GameContext.AddPlayerAsync(this).ConfigureAwait(false);
        await this.SetSelectedCharacterAsync(character).ConfigureAwait(false);
    }

    /// <summary>
    /// How often (and how recently) a specific player killed this bot.
    /// </summary>
    private sealed record DeathRecord(int Count, DateTime LastDeathUtc);

    /// <summary>
    /// A death site the bot avoids when picking hunting grounds, after repeated deaths there.
    /// </summary>
    private sealed record DeathSite(Point Position, GameMapDefinition Map, DateTime AvoidUntilUtc);

    /// <summary>
    /// The most recent aggression against this bot: who attacked and when.
    /// </summary>
    private sealed record Aggression(Player Aggressor, DateTime AtUtc);
}
