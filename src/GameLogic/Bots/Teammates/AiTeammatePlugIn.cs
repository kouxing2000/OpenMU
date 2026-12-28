// <copyright file="AiTeammatePlugIn.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots.Teammates;

using System.Collections.Concurrent;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using MUnique.OpenMU.GameLogic.Attributes;
using MUnique.OpenMU.GameLogic.MiniGames;
using MUnique.OpenMU.GameLogic.NPC;
using MUnique.OpenMU.GameLogic.Offline;
using MUnique.OpenMU.GameLogic.PlugIns;
using MUnique.OpenMU.GameLogic.PlugIns.PeriodicTasks;
using MUnique.OpenMU.GameLogic.Views;
using MUnique.OpenMU.Persistence;
using MUnique.OpenMU.Persistence.Teammates;
using MUnique.OpenMU.PlugIns;
using Nito.AsyncEx;

/// <summary>
/// Lets one bot per player talk with the help of a language model: the teammate. It remembers everything they said to each
/// other, comments on what happens, and can be talked into decisions about its build and its outfit.
/// </summary>
/// <remarks>
/// It fights, heals and shops like every other bot. The language model runs in the brain, a program of the player (see
/// <see cref="ITeammateBrain"/>). As long as the brain doesn't answer, the teammate talks like the other bots, see
/// <see cref="BotChatPlugIn"/>.
/// </remarks>
[PlugIn]
[Display(Name = nameof(PlugInResources.AiTeammatePlugIn_Name), Description = nameof(PlugInResources.AiTeammatePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("4B8E27D1-60F9-4C35-A7E2-9D13C5B80F46")]
public sealed class AiTeammatePlugIn
    : IFeaturePlugIn,
    IChatMessageSentPlugIn,
    IWhisperMessageReceivedPlugIn,
    IBotPartyJoinedPlugIn,
    IBotShoppedPlugIn,
    IBotWingsEarnedPlugIn,
    ICharacterLevelUpPlugIn,
    IAttackableGotKilledPlugIn,
    IMonsterItemDroppedPlugIn,
    IObjectAddedToMapPlugIn,
    IMiniGameEntranceOpenedPlugIn,
    IMiniGameEndedPlugIn,
    IItemMovedPlugIn,
    IPeriodicTaskPlugIn,
    ISupportCustomConfiguration<AiTeammateConfiguration>,
    ISupportDefaultCustomConfiguration
{
    /// <summary>
    /// How close the teammate must be to hear what the player says in the normal chat, or to notice a monster.
    /// </summary>
    private const byte HearingRange = 12;

    /// <summary>
    /// The first character of a message for the party. It isn't part of what the player says.
    /// </summary>
    private const char PartyPrefix = '~';

    /// <summary>
    /// With less health, there is no time to chat.
    /// </summary>
    private const float MinimumHealthShare = 0.35f;

    /// <summary>
    /// The highest number of characters about an old friend, because they are sent with every question.
    /// </summary>
    private const int MaximumBackgroundLength = 6000;

    /// <summary>
    /// How long the brain isn't asked again after it didn't answer.
    /// </summary>
    private static readonly TimeSpan PauseAfterFailure = TimeSpan.FromMinutes(1);

    private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(10);

    private static readonly TimeSpan SameGearTime = TimeSpan.FromDays(1);

    private readonly ITeammateBrain? _brain;
    private readonly ITeammateRepository _repository;
    private readonly ConcurrentDictionary<Guid, TeammateMind> _minds = new();
    private readonly TeammateMemories _memories;
    private readonly AsyncLock _loadLock = new();
    private readonly ConcurrentDictionary<IGameContext, DateTime> _nextChecks = new();
    private bool _isLoaded;
    private DateTime _brainPausedUntilUtc;
    private bool _isFailureReported;

    /// <summary>
    /// Initializes a new instance of the <see cref="AiTeammatePlugIn"/> class, which only creates the default configuration.
    /// </summary>
    public AiTeammatePlugIn()
        : this(null)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="AiTeammatePlugIn"/> class.
    /// </summary>
    /// <param name="brain">The way to the brain; without it, there are no teammates.</param>
    /// <param name="repository">The repository of the memory; without it, the teammates forget everything when the server stops.</param>
    [ActivatorUtilitiesConstructor]
    public AiTeammatePlugIn(ITeammateBrain? brain, ITeammateRepository? repository = null)
    {
        this._brain = brain;
        this._repository = repository ?? new InMemoryTeammateRepository();
        this._memories = new TeammateMemories(this._repository, () => this._minds.Values.Select(mind => mind.Profile));
    }

    /// <inheritdoc />
    public AiTeammateConfiguration? Configuration { get; set; }

    /// <summary>
    /// Gets the configuration, or the default one.
    /// </summary>
    public AiTeammateConfiguration CurrentConfiguration => this.Configuration ??= new AiTeammateConfiguration();

    private bool IsBrainAvailable => this._brain is not null && DateTime.UtcNow >= this._brainPausedUntilUtc;

    /// <inheritdoc />
    public object CreateDefaultConfig() => new AiTeammateConfiguration();

    /// <summary>
    /// Checks if the brain can be reached.
    /// </summary>
    /// <param name="logger">The logger.</param>
    /// <returns><c>true</c>, if it can.</returns>
    public async ValueTask<bool> CheckBrainAsync(ILogger logger)
    {
        if (this._brain is null)
        {
            return false;
        }

        try
        {
            using var timeout = new CancellationTokenSource(CheckInterval);
            await this._brain.CheckAsync(new Uri(this.CurrentConfiguration.BrainAddress), timeout.Token).ConfigureAwait(false);
            this._brainPausedUntilUtc = DateTime.MinValue;
            this._isFailureReported = false;
            return true;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "The brain of the teammates at {Address} can't be reached.", this.CurrentConfiguration.BrainAddress);
            return false;
        }
    }

    /// <summary>
    /// Follows the changes which somebody else, e.g. the admin panel, made in the repository. Who is in the middle of a
    /// conversation goes on with it, unless it was deleted.
    /// </summary>
    public async ValueTask ReloadAsync()
    {
        using var l = await this._loadLock.LockAsync().ConfigureAwait(false);
        if (!this._isLoaded)
        {
            return;
        }

        var profiles = await this._repository.GetProfilesAsync().ConfigureAwait(false);
        foreach (var mind in this._minds.Values.ExceptBy(profiles.Select(profile => profile.Id), mind => mind.Profile.Id).ToList())
        {
            mind.Delete();
            this._minds.TryRemove(mind.Profile.Id, out _);
            BotChoices.Set(mind.Profile.TeammateName, null);
        }

        this.Load(profiles);
        await this._memories.RefreshAllAsync().ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask ChatMessageSentAsync(Player sender, string message, ChatMessageType messageType, Player? receiver)
    {
        if (this.FindAddressee(sender, message, messageType) is { } pair)
        {
            await this.HearAsync(pair.Mind, pair.Teammate, sender, message, messageType).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public void WhisperMessageReceived(Player sender, Player receiver, string message, CancelEventArgs cancelEventArgs)
    {
        if (this.IsBrainAvailable
            && receiver is OfflinePlayer teammate
            && this.FindMind(teammate, sender) is { } mind)
        {
            this.Run(sender, () => this.HearAsync(mind, teammate, sender, message, ChatMessageType.Whisper));
        }
    }

    /// <inheritdoc />
    public void BotJoinedParty(Player bot, Player inviter)
    {
        this.Run(bot, async () =>
        {
            // After a restart of the server, the player can be back before the first periodic check.
            await this.LoadAsync().ConfigureAwait(false);
            if (this.FindPair(bot) is { } pair)
            {
                await this.UpdateNamesAsync(pair).ConfigureAwait(false);
                await this.TellAsync(pair, TeammateOccasionKind.MetAgain, nameof(PlugInResources.AiTeammate_MetAgain)).ConfigureAwait(false);
            }
        });
    }

    /// <inheritdoc />
    public void BotShopped(Player bot, IReadOnlyCollection<Item> items)
    {
        if (this.FindPair(bot) is { } pair)
        {
            var names = string.Join(", ", items.Select(item => TeammateFacts.DescribeItem(item, pair.Friend.Culture)));
            this.Run(bot, () => this.TellAsync(pair, TeammateOccasionKind.NewGear, nameof(PlugInResources.AiTeammate_NewGear), false, names));
        }
    }

    /// <inheritdoc />
    public void BotEarnedWings(Player bot, Item wings)
    {
        if (this.FindPair(bot) is { } pair)
        {
            this.Run(bot, () => this.TellAsync(pair, TeammateOccasionKind.NewWings, nameof(PlugInResources.AiTeammate_NewWings), true, TeammateFacts.DescribeItem(wings, pair.Friend.Culture)));
        }
    }

    /// <inheritdoc />
    public void CharacterLeveledUp(Player player)
    {
        if (this.FindPair(player) is not { } pair)
        {
            return;
        }

        var level = (int)(player.Attributes?[Stats.Level] ?? 0);
        var (kind, text) = ReferenceEquals(player, pair.Friend)
            ? (TeammateOccasionKind.FriendLevelUp, nameof(PlugInResources.AiTeammate_FriendLevelUp))
            : (TeammateOccasionKind.LevelUp, nameof(PlugInResources.AiTeammate_LevelUp));
        this.Run(player, () => this.TellAsync(pair, kind, text, TeammateMind.IsMilestone(level), level));
    }

    /// <inheritdoc />
    public ValueTask AttackableGotKilledAsync(IAttackable killed, IAttacker? killer)
    {
        if (killed is Player player && this.FindPair(player) is { } pair)
        {
            var culture = pair.Friend.Culture;
            var killerName = killer switch
            {
                Player otherPlayer => otherPlayer.Name,
                NonPlayerCharacter monster => monster.Definition.Designation.GetTranslation(culture),
                _ => null,
            };
            var (kind, text) = ReferenceEquals(player, pair.Friend)
                ? (TeammateOccasionKind.FriendDied, nameof(PlugInResources.AiTeammate_FriendDied))
                : (TeammateOccasionKind.Died, nameof(PlugInResources.AiTeammate_Died));
            this.Run(player, () => this.TellAsync(pair, kind, text, true, killerName ?? "?"));
        }

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public ValueTask MonsterItemDroppedAsync(AttackableNpcBase monster, Player killer, DroppedItem droppedItem)
    {
        if ((droppedItem.Item.IsExcellent() || droppedItem.Item.IsAncient()) && this.FindPair(killer) is { } pair)
        {
            var culture = pair.Friend.Culture;
            var item = TeammateFacts.DescribeItem(droppedItem.Item, culture);
            var monsterName = monster.Definition.Designation.GetTranslation(culture);
            this.Run(killer, () => this.TellAsync(pair, TeammateOccasionKind.RareDrop, nameof(PlugInResources.AiTeammate_RareDrop), true, item, monsterName, killer.Name));
        }

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public ValueTask ObjectAddedToMapAsync(GameMap map, ILocateable addedObject)
    {
        // Called for every object added to a map - so the cheap checks come first.
        if (this._minds.IsEmpty || addedObject is not Monster monster)
        {
            return ValueTask.CompletedTask;
        }

        var pairs = map.GetAttackablesInRange(monster.Position, HearingRange)
            .OfType<OfflinePlayer>()
            .Select(this.FindPair)
            .OfType<Pair>()
            .ToList();
        foreach (var pair in pairs.Where(pair => pair.Friend.GameContext.FeaturePlugIns.GetPlugIn<BotChatPlugIn>()?.IsNotableMonster(monster.Definition.Number) == true))
        {
            var name = monster.Definition.Designation.GetTranslation(pair.Friend.Culture);
            this.Run(pair.Friend, () => this.TellAsync(pair, TeammateOccasionKind.BossNearby, nameof(PlugInResources.AiTeammate_BossNearby), true, name));
        }

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public ValueTask MiniGameEntranceOpenedAsync(MiniGameContext miniGame)
    {
        foreach (var pair in this.FindPairs(miniGame.GameContext).Where(pair => BotMiniGameHandler.IsEligible(pair.Friend, miniGame.Definition, out _)))
        {
            var name = miniGame.Definition.Name.GetTranslation(pair.Friend.Culture);
            this.Run(pair.Friend, () => this.TellAsync(pair, TeammateOccasionKind.EventOpen, nameof(PlugInResources.AiTeammate_EventOpen), false, name));
        }

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public ValueTask MiniGameEndedAsync(MiniGameContext miniGame, Player? winner, IReadOnlyCollection<Player> finishers)
    {
        foreach (var pair in finishers.OfType<OfflinePlayer>().Select(this.FindPair).OfType<Pair>())
        {
            var name = miniGame.Definition.Name.GetTranslation(pair.Friend.Culture);
            this.Run(pair.Friend, () => this.TellAsync(pair, TeammateOccasionKind.EventFinished, nameof(PlugInResources.AiTeammate_EventFinished), true, name));
        }

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public async ValueTask ItemMovedAsync(Player player, Item item)
    {
        if (player is OfflinePlayer
            || item.ItemSlot >= InventoryConstants.EquippableSlotsCount
            || (item.ItemSlot != InventoryConstants.WingsSlot && !item.IsExcellent() && !item.IsAncient())
            || !ReferenceEquals(player.Inventory?.GetItem(item.ItemSlot), item)
            || this.FindPair(player) is not { } pair)
        {
            return;
        }

        var name = TeammateFacts.DescribeItem(item, player.Culture);
        var text = TeammateTexts.Get(nameof(PlugInResources.AiTeammate_FriendNewGear), player.Culture, name);
        if (!(await pair.Mind.GetMemoryAsync().ConfigureAwait(false)).Contains(text, DateTime.UtcNow - SameGearTime))
        {
            this.Run(player, () => this.TellAsync(pair, TeammateOccasionKind.FriendNewGear, nameof(PlugInResources.AiTeammate_FriendNewGear), true, name));
        }
    }

    /// <inheritdoc />
    public async ValueTask ExecuteTaskAsync(GameContext gameContext)
    {
        var now = DateTime.UtcNow;
        if (this._nextChecks.TryGetValue(gameContext, out var nextCheck) && now < nextCheck)
        {
            return;
        }

        this._nextChecks[gameContext] = now + CheckInterval;
        await this.LoadAsync().ConfigureAwait(false);
        foreach (var pair in this.FindPairs(gameContext).Where(pair => pair.Mind.IsTooQuiet(this.CurrentConfiguration.QuietTime)))
        {
            await this.TellAsync(pair, TeammateOccasionKind.Quiet, nameof(PlugInResources.AiTeammate_Quiet)).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public void ForceStart()
    {
        // There is no schedule.
    }

    /// <summary>
    /// Gets the active plug-in.
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    /// <returns>The plug-in; <c>null</c>, if it isn't active.</returns>
    internal static AiTeammatePlugIn? Get(IGameContext gameContext) => gameContext.FeaturePlugIns.GetPlugIn<AiTeammatePlugIn>();

    /// <summary>
    /// Determines whether the bot talks with its brain at the moment, so that it doesn't need the lines of the other bots.
    /// </summary>
    /// <param name="bot">The bot.</param>
    /// <returns><c>true</c>, if it does.</returns>
    internal static bool SpeaksForItself(Player bot)
        => Get(bot.GameContext) is { IsBrainAvailable: true } plugIn && plugIn.FindPair(bot) is not null;

    /// <summary>
    /// Determines whether the teammate of the player answers the message, so that no other bot has to.
    /// </summary>
    /// <param name="sender">The player.</param>
    /// <param name="message">The message.</param>
    /// <param name="messageType">The chat in which the player said it.</param>
    /// <returns><c>true</c>, if it does.</returns>
    internal static bool WillAnswer(Player sender, string message, ChatMessageType messageType)
        => Get(sender.GameContext)?.FindAddressee(sender, message, messageType) is not null;

    /// <summary>
    /// Gets the current teammate of a player.
    /// </summary>
    /// <param name="friend">The player.</param>
    /// <returns>The mind of the teammate, no matter if it's in the game; <c>null</c>, if the player has none.</returns>
    internal async ValueTask<TeammateMind?> GetTeammateAsync(Player friend)
    {
        await this.LoadAsync().ConfigureAwait(false);
        return this._minds.Values.FirstOrDefault(mind => mind.Profile.IsActive && mind.Profile.FriendId == friend.SelectedCharacter?.Id);
    }

    /// <summary>
    /// Makes a bot of the party the teammate of the player. If they were friends before, it still remembers everything. An old
    /// friend can be another bot each time, and one bot can be several old friends, one after the other.
    /// </summary>
    /// <param name="friend">The player.</param>
    /// <param name="botName">The name of the bot.</param>
    /// <param name="oldFriend">The old friend who the teammate is from now on; <c>null</c>, if it's the same as the last time.</param>
    /// <returns>The teammate; <c>null</c>, if there is no such bot in the party.</returns>
    internal async ValueTask<OfflinePlayer?> AdoptAsync(Player friend, string botName, OldFriend? oldFriend = null)
    {
        if (friend.SelectedCharacter is not { } friendCharacter
            || friend.Party?.PartyList
                .OfType<OfflinePlayer>()
                .FirstOrDefault(member => member.Account?.IsBot == true && string.Equals(member.Name, botName, StringComparison.OrdinalIgnoreCase))
                is not { SelectedCharacter: { } character } teammate)
        {
            return null;
        }

        await this.LoadAsync().ConfigureAwait(false);
        var minds = this._minds.Values
            .Where(m => m.Profile.FriendId == friendCharacter.Id && m.Profile.TeammateId == character.Id)
            .OrderByDescending(m => m.Profile.LastAdoptedAt)
            .ToList();
        var mind = oldFriend is null
            ? minds.FirstOrDefault()
            : minds.FirstOrDefault(m => string.Equals(m.Profile.OldFriendName, oldFriend.Name, StringComparison.OrdinalIgnoreCase))
              ?? minds.FirstOrDefault(m => m.Profile.OldFriendName.Length == 0);
        if (mind?.Profile.IsActive != true)
        {
            await this.LeaveAsync(friend).ConfigureAwait(false);
        }

        mind ??= new TeammateMind(
            new TeammateProfile
            {
                TeammateId = character.Id,
                FriendId = friendCharacter.Id,
                AdoptedAt = DateTime.UtcNow,
            },
            this._repository,
            this._memories);
        mind.Profile.TeammateName = teammate.Name;
        mind.Profile.FriendName = friend.Name;
        mind.Profile.FriendAccountId = friend.Account?.GetId() ?? Guid.Empty;
        mind.Profile.LastAdoptedAt = DateTime.UtcNow;
        mind.Profile.IsActive = true;

        // The choices are about the character, and not about the person who plays it.
        mind.Profile.Choices = TeammateMind.WriteChoices(BotChoices.Get(teammate.Name));
        if (oldFriend is not null)
        {
            mind.Profile.OldFriendName = oldFriend.Name;
            mind.Profile.Background = oldFriend.Background;
        }

        await this._repository.SaveProfileAsync(mind.Profile).ConfigureAwait(false);
        this._minds[mind.Profile.Id] = mind;
        await this._memories.RefreshAsync(mind.Profile).ConfigureAwait(false);

        // It should be there the next time, too.
        await BotRegularTeam.AddAsync(friend, [teammate]).ConfigureAwait(false);
        this._brainPausedUntilUtc = DateTime.MinValue;
        this._isFailureReported = false;
        await this.TellAsync(new Pair(mind, teammate, friend), TeammateOccasionKind.Adopted, await PrepareGreetingAsync(mind, teammate, friend).ConfigureAwait(false), false, friend.Name).ConfigureAwait(false);
        return teammate;
    }

    /// <summary>
    /// Asks the brain for what the player wrote about an old friend. If it knows nothing, but the player met this friend
    /// before, it's what was known then.
    /// </summary>
    /// <param name="friend">The player.</param>
    /// <param name="name">The name of the old friend.</param>
    /// <returns>The old friend; <c>null</c>, if nobody knows the name.</returns>
    internal async ValueTask<OldFriend?> FindOldFriendAsync(Player friend, string name)
    {
        if (this._brain is null)
        {
            return null;
        }

        using var timeout = new CancellationTokenSource(CheckInterval);
        var text = await this._brain.GetFriendAsync(new Uri(this.CurrentConfiguration.BrainAddress), name, timeout.Token).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(text))
        {
            await this.LoadAsync().ConfigureAwait(false);
            return this._minds.Values
                .Select(mind => mind.Profile)
                .Where(profile => profile.FriendAccountId == friend.Account?.GetId() && string.Equals(profile.OldFriendName, name, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(profile => profile.LastAdoptedAt)
                .Select(profile => new OldFriend(profile.OldFriendName, profile.Background))
                .FirstOrDefault();
        }

        if (text.Length > MaximumBackgroundLength)
        {
            // Half of a character, e.g. of an emoji, couldn't be stored.
            text = text[..(char.IsHighSurrogate(text[MaximumBackgroundLength - 1]) ? MaximumBackgroundLength - 1 : MaximumBackgroundLength)];
        }

        return new OldFriend(name, text);
    }

    /// <summary>
    /// Makes the teammate of the player an ordinary bot again. Its memory is kept.
    /// </summary>
    /// <param name="friend">The player.</param>
    /// <returns>The profile of the teammate; <c>null</c>, if there was none.</returns>
    internal async ValueTask<TeammateProfile?> LeaveAsync(Player friend)
    {
        if (await this.GetTeammateAsync(friend).ConfigureAwait(false) is not { } mind)
        {
            return null;
        }

        mind.Profile.IsActive = false;
        await this._repository.SaveProfileAsync(mind.Profile).ConfigureAwait(false);
        return mind.Profile;
    }

    /// <summary>
    /// Loads the profiles. What the bots decided counts even if nobody talks to them at the moment.
    /// </summary>
    internal async ValueTask LoadAsync()
    {
        if (this._isLoaded)
        {
            return;
        }

        using var l = await this._loadLock.LockAsync().ConfigureAwait(false);
        if (this._isLoaded)
        {
            return;
        }

        this.Load(await this._repository.GetProfilesAsync().ConfigureAwait(false));
        this._isLoaded = true;
    }

    /// <summary>
    /// Finds out what the greeting is about. An old friend remembers with which characters they play from now on.
    /// </summary>
    /// <returns>The name of the text.</returns>
    private static async ValueTask<string> PrepareGreetingAsync(TeammateMind mind, OfflinePlayer teammate, Player friend)
    {
        if (mind.Profile.OldFriendName.Length == 0)
        {
            return nameof(PlugInResources.AiTeammate_Adopted);
        }

        var memory = await mind.GetMemoryAsync().ConfigureAwait(false);
        var isNew = memory.Count == 0;
        var characters = TeammateTexts.Get(
            nameof(PlugInResources.AiTeammate_Characters),
            friend.Culture,
            teammate.Name,
            TeammateFacts.GetClassName(teammate, friend.Culture),
            friend.Name,
            TeammateFacts.GetClassName(friend, friend.Culture));
        if (!memory.Contains(characters, DateTime.MinValue))
        {
            await mind.RememberEventAsync(characters).ConfigureAwait(false);
        }

        return isNew ? nameof(PlugInResources.AiTeammate_Reunited) : nameof(PlugInResources.AiTeammate_BackAgain);
    }

    private static bool HasTimeToTalk(Player player)
        => !player.IsAlive
           || player.Attributes is not { } attributes
           || attributes[Stats.CurrentHealth] >= attributes[Stats.MaximumHealth] * MinimumHealthShare;

    private void Load(IEnumerable<TeammateProfile> profiles)
    {
        foreach (var profile in profiles.OrderBy(profile => profile.IsActive))
        {
            if (this._minds.TryGetValue(profile.Id, out var mind))
            {
                mind.Profile.IsActive = profile.IsActive;
            }
            else
            {
                this._minds[profile.Id] = new TeammateMind(profile, this._repository, this._memories);
            }

            if (TeammateMind.ReadChoices(profile) is { } choices && choices != new BotChoices())
            {
                BotChoices.Set(profile.TeammateName, choices);
            }
        }
    }

    /// <summary>
    /// Finds the teammate of a player who said something, if it's meant for it: everything the player says to the party or
    /// near the teammate, unless it's for somebody else.
    /// </summary>
    private Pair? FindAddressee(Player sender, string message, ChatMessageType messageType)
    {
        if (!this.IsBrainAvailable
            || messageType is not (ChatMessageType.Party or ChatMessageType.Normal)
            || sender is OfflinePlayer
            || this.FindPair(sender) is not { } pair)
        {
            return null;
        }

        var isNear = ReferenceEquals(sender.CurrentMap, pair.Teammate.CurrentMap) && sender.GetDistanceTo(pair.Teammate) <= HearingRange;
        var isForSomebodyElse = !BotChatComposer.MentionsName(message, pair.Teammate.Name)
                                && (sender.Party?.PartyList.OfType<Player>() ?? [])
                                .Concat(sender.CurrentMap?.GetAttackablesInRange(sender.Position, HearingRange).OfType<Player>() ?? [])
                                .Any(other => other != sender && BotChatComposer.MentionsName(message, other.Name));
        return (messageType == ChatMessageType.Party || isNear) && !isForSomebodyElse ? pair : null;
    }

    private IEnumerable<Pair> FindPairs(IGameContext gameContext)
        => this._minds.Values
            .Where(mind => mind.Profile.IsActive)
            .Select(mind => gameContext.GetPlayerByCharacterName(mind.Profile.FriendName))
            .OfType<Player>()
            .Select(this.FindPair)
            .OfType<Pair>();

    /// <summary>
    /// Finds the player and the teammate who belong together, if they are in the same party.
    /// </summary>
    private Pair? FindPair(Player player)
    {
        if (this._minds.IsEmpty || player.Party is not { } party)
        {
            return null;
        }

        var members = party.PartyList.OfType<Player>().ToList();
        foreach (var teammate in player is OfflinePlayer bot ? [bot] : members.OfType<OfflinePlayer>())
        {
            foreach (var friend in player is OfflinePlayer ? members.Where(member => member is not OfflinePlayer) : [player])
            {
                if (this.FindMind(teammate, friend) is { } mind)
                {
                    return new Pair(mind, teammate, friend);
                }
            }
        }

        return null;
    }

    private TeammateMind? FindMind(OfflinePlayer teammate, Player friend)
        => this._minds.Values.FirstOrDefault(mind => mind.Profile.IsActive
                                                     && mind.Profile.TeammateId == teammate.SelectedCharacter?.Id
                                                     && mind.Profile.FriendId == friend.SelectedCharacter?.Id);

    private ValueTask HearAsync(TeammateMind mind, OfflinePlayer teammate, Player friend, string message, ChatMessageType channel)
        => mind.HearAsync(this.CreateTalk(teammate, friend), message.TrimStart(PartyPrefix, ' '), channel);

    /// <summary>
    /// Tells the teammate what happened.
    /// </summary>
    private ValueTask TellAsync(Pair pair, string kind, string textName, bool isMemorable = false, params object?[] arguments)
    {
        // Whoever was just chosen always says hello, because the player waits for it.
        if (kind != TeammateOccasionKind.Adopted && (!HasTimeToTalk(pair.Friend) || !HasTimeToTalk(pair.Teammate)))
        {
            return ValueTask.CompletedTask;
        }

        var text = TeammateTexts.Get(textName, pair.Friend.Culture, arguments);
        return pair.Mind.ExperienceAsync(this.CreateTalk(pair.Teammate, pair.Friend), kind, text, isMemorable);
    }

    private TeammateTalk CreateTalk(OfflinePlayer teammate, Player friend)
        => new(teammate, friend, this.CurrentConfiguration, () => this.IsBrainAvailable, (instructions, situation) => this.AskAsync(friend, instructions, situation));

    private async ValueTask<string?> AskAsync(Player friend, string instructions, TeammateSituation situation)
    {
        var configuration = this.CurrentConfiguration;
        try
        {
            using var timeout = new CancellationTokenSource(configuration.AnswerTimeout);
            var answer = await this._brain!.ThinkAsync(new Uri(configuration.BrainAddress), instructions, situation, timeout.Token).ConfigureAwait(false);
            this._isFailureReported = false;
            return answer;
        }
        catch (Exception ex)
        {
            this._brainPausedUntilUtc = DateTime.UtcNow + PauseAfterFailure;
            friend.Logger.LogWarning(ex, "The brain of the teammate '{Name}' at {Address} didn't answer.", situation.Me.Name, configuration.BrainAddress);
            if (!this._isFailureReported)
            {
                this._isFailureReported = true;
                await friend.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.AdoptBrainUnreachableFormat), situation.Me.Name, configuration.BrainAddress).ConfigureAwait(false);
            }

            return null;
        }
    }

    private async ValueTask UpdateNamesAsync(Pair pair)
    {
        var profile = pair.Mind.Profile;
        var accountId = pair.Friend.Account?.GetId() ?? Guid.Empty;
        if (profile.TeammateName == pair.Teammate.Name && profile.FriendName == pair.Friend.Name && profile.FriendAccountId == accountId)
        {
            return;
        }

        profile.FriendAccountId = accountId;
        BotChoices.Set(pair.Teammate.Name, TeammateMind.ReadChoices(profile));
        profile.TeammateName = pair.Teammate.Name;
        profile.FriendName = pair.Friend.Name;
        await this._repository.SaveProfileAsync(profile).ConfigureAwait(false);
        await this._memories.RefreshAsync(profile).ConfigureAwait(false);
    }

    /// <summary>
    /// Runs the action, without holding up the game.
    /// </summary>
    private void Run(Player player, Func<ValueTask> action)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                await action().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                player.Logger.LogError(ex, "A teammate couldn't handle an event.");
            }
        });
    }

    private sealed record Pair(TeammateMind Mind, OfflinePlayer Teammate, Player Friend);
}
