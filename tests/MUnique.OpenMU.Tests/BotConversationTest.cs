// <copyright file="BotConversationTest.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Tests;

using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using MUnique.OpenMU.DataModel.Configuration;
using MUnique.OpenMU.DataModel.Configuration.Items;
using MUnique.OpenMU.DataModel.Entities;
using MUnique.OpenMU.GameLogic;
using MUnique.OpenMU.GameLogic.Bots;
using MUnique.OpenMU.GameLogic.Offline;
using MUnique.OpenMU.GameLogic.PlugIns;
using MUnique.OpenMU.GameLogic.Views;
using MUnique.OpenMU.Interfaces;
using MUnique.OpenMU.Pathfinding;

/// <summary>
/// Tests which bots have a conversation, and who hears it (<see cref="BotChatPlugIn"/>).
/// </summary>
[TestFixture]
public class BotConversationTest
{
    private const string Opener = "my potions are running low";

    private const string JoinLine = "right?";

    private GameContext _gameContext = null!;

    private GameMap _map = null!;

    private BotChatPlugIn _plugIn = null!;

    private Player _player = null!;

    /// <summary>
    /// Creates a player with two bots next to it, who have a conversation as soon as they may.
    /// </summary>
    /// <returns>The task.</returns>
    [SetUp]
    public async ValueTask SetUpAsync()
    {
        this._gameContext = (GameContext)GameContextTestHelper.CreateGameContext();
        this._map = new GameMap(new GameMapDefinition(), TimeSpan.FromMinutes(1), 8);
        this._plugIn = new BotChatPlugIn
        {
            Configuration = new BotChatConfiguration
            {
                ConversationInterval = TimeSpan.Zero,
                Conversations = { new BotConversation { Opener = Opener, Reply = "the shop here sells them cheap" } },
                ConversationJoinLines = { new BotChatLine { Text = JoinLine } },
            },
        };
        this._gameContext.PlugInManager.RegisterPlugIn<IPeriodicTaskPlugIn, BotChatPlugIn>();
        this._player = await PlayerTestHelper.CreatePlayerAsync(this._gameContext).ConfigureAwait(false);
        await this.EnterAsync(this._player, new Point(100, 100)).ConfigureAwait(false);
    }

    /// <summary>
    /// Without a party, two bots near the player talk in the normal chat by default.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async ValueTask BotsNearThePlayerTalkByDefaultAsync()
    {
        await this.CreateBotsNearThePlayerAsync().ConfigureAwait(false);

        await this._plugIn.ExecuteTaskAsync(this._gameContext).ConfigureAwait(false);

        this.VerifyHeard(ChatMessageType.Normal, Times.Once());
    }

    /// <summary>
    /// When just the party may talk, the player without a party hears nothing of the bots around.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async ValueTask StrangersKeepQuietWhenOnlyThePartyTalksAsync()
    {
        this._plugIn.Configuration!.ConversationsInPartyOnly = true;
        await this.CreateBotsNearThePlayerAsync().ConfigureAwait(false);

        await this._plugIn.ExecuteTaskAsync(this._gameContext).ConfigureAwait(false);

        this.VerifyHeard(ChatMessageType.Normal, Times.Never());
        this.VerifyHeard(ChatMessageType.Party, Times.Never());
    }

    /// <summary>
    /// When just the party may talk, its bots talk in the party chat, also when they stand apart from
    /// each other.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async ValueTask BotsOfThePartyTalkInThePartyChatAsync()
    {
        this._plugIn.Configuration!.ConversationsInPartyOnly = true;
        await this.CreateBotsNearThePlayerAsync().ConfigureAwait(false);
        await this.CreatePartyAsync().ConfigureAwait(false);

        await this._plugIn.ExecuteTaskAsync(this._gameContext).ConfigureAwait(false);

        this.VerifyHeard(ChatMessageType.Party, Times.Once());
        this.VerifyHeard(ChatMessageType.Normal, Times.Never());
    }

    /// <summary>
    /// The player who chimes in in the party chat right after the conversation gets an answer there.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async ValueTask ThePlayerCanChimeInInThePartyChatAsync()
    {
        this._plugIn.Configuration!.ConversationsInPartyOnly = true;
        await this.CreatePartyAsync().ConfigureAwait(false);
        var answered = new TaskCompletionSource();
        this.View.Setup(v => v.ChatMessageAsync(JoinLine, It.IsAny<string>(), ChatMessageType.Party))
            .Returns(() =>
            {
                answered.TrySetResult();
                return ValueTask.CompletedTask;
            });

        await this._plugIn.ExecuteTaskAsync(this._gameContext).ConfigureAwait(false);
        await this._plugIn.ChatMessageSentAsync(this._player, "haha", ChatMessageType.Party, null).ConfigureAwait(false);

        // The bot types its answer for some seconds.
        await answered.Task.WaitAsync(TimeSpan.FromSeconds(20)).ConfigureAwait(false);
    }

    /// <summary>
    /// A bot tells the party of the player what it bought, but only the first items when there are many. A bot
    /// without a player in its party keeps it to itself.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async ValueTask BotTellsThePartyWhatItBoughtAsync()
    {
        this._plugIn.Configuration!.PartyChatChancePercent = 100;
        this._plugIn.Configuration.PurchaseLines.Add(new BotChatLine { Text = "just bought {items}" });
        await this.CreatePartyAsync().ConfigureAwait(false);
        var stranger = await this.CreateBotAsync(new Point(102, 100)).ConfigureAwait(false);
        var heard = new TaskCompletionSource<string>();
        this.View.Setup(v => v.ChatMessageAsync(It.IsAny<string>(), It.IsAny<string>(), ChatMessageType.Party))
            .Returns((string message, string _, ChatMessageType _) =>
            {
                heard.TrySetResult(message);
                return ValueTask.CompletedTask;
            });
        var items = new[] { ("Helm", 9), ("Armor", 7), ("Gloves", 0), ("Boots", 9) }
            .Select(item => new Item { Definition = new ItemDefinition { Name = item.Item1 }, Level = (byte)item.Item2 })
            .ToList();

        this._plugIn.BotShopped(stranger, items);
        this._plugIn.BotShopped(this._player.Party!.PartyList.OfType<OfflinePlayer>().First(), items);

        // The bot types for some seconds.
        Assert.That(await heard.Task.WaitAsync(TimeSpan.FromSeconds(20)).ConfigureAwait(false), Is.EqualTo("just bought Helm +9, Armor +7, Gloves …"));
        this.View.Verify(v => v.ChatMessageAsync(It.IsAny<string>(), It.IsAny<string>(), ChatMessageType.Normal), Times.Never());
    }

    private Mock<IChatViewPlugIn> View => Mock.Get(this._player.ViewPlugIns.GetPlugIn<IChatViewPlugIn>()!);

    private async ValueTask CreatePartyAsync()
    {
        var first = await this.CreateBotAsync(new Point(100, 110)).ConfigureAwait(false);
        var second = await this.CreateBotAsync(new Point(130, 100)).ConfigureAwait(false);
        var party = new Party(new PartyManager(5, new NullLogger<Party>()), 5, new NullLogger<Party>());
        foreach (var member in new[] { this._player, first, second })
        {
            await party.AddAsync(member).ConfigureAwait(false);
        }
    }

    private async ValueTask CreateBotsNearThePlayerAsync()
    {
        await this.CreateBotAsync(new Point(102, 100)).ConfigureAwait(false);
        await this.CreateBotAsync(new Point(102, 102)).ConfigureAwait(false);
    }

    private void VerifyHeard(ChatMessageType type, Times times)
        => this.View.Verify(v => v.ChatMessageAsync(Opener, It.IsAny<string>(), type), times);

    private async ValueTask<OfflinePlayer> CreateBotAsync(Point position)
    {
        var bot = await PlayerTestHelper.CreateOfflineLevelingPlayerAsync(this._gameContext).ConfigureAwait(false);
        bot.Account!.IsBot = true;
        await this.EnterAsync(bot, position).ConfigureAwait(false);
        await bot.AddObserverAsync(this._player).ConfigureAwait(false);
        return bot;
    }

    private async ValueTask EnterAsync(Player player, Point position)
    {
        await player.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        player.IsAlive = true;
        player.SetCurrentMapSilently(this._map);
        player.Position = position;
        await this._gameContext.AddPlayerAsync(player).ConfigureAwait(false);
    }
}
