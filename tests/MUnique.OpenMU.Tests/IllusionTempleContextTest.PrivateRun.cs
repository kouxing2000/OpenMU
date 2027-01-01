// <copyright file="IllusionTempleContextTest.PrivateRun.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Tests;

using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using MUnique.OpenMU.DataModel.Configuration;
using MUnique.OpenMU.GameLogic;
using MUnique.OpenMU.GameLogic.Bots;
using MUnique.OpenMU.GameLogic.MiniGames;
using MUnique.OpenMU.GameLogic.Offline;
using MUnique.OpenMU.GameLogic.PlayerActions.MiniGames;
using MUnique.OpenMU.GameLogic.PlugIns;
using MUnique.OpenMU.GameLogic.PlugIns.ChatCommands;
using MUnique.OpenMU.Pathfinding;

/// <content>
/// Tests the run which a player starts with <c>/it</c>: the party stays together, bots are the opponents, and the bots of
/// both teams fetch the relic.
/// </content>
public partial class IllusionTempleContextTest
{
    /// <summary>
    /// Tests that the party isn't split up, neither at the start nor when a member leaves, and that the opponents get
    /// a party of their own.
    /// </summary>
    [Test]
    public async ValueTask PrivateRunKeepsThePartyTogetherAsync()
    {
        var (temple, player, team, rivals) = await StartPrivateRunAsync().ConfigureAwait(false);
        await using var context = temple.ConfigureAwait(false);
        var party = player.Party;

        Assert.Multiple(() =>
        {
            Assert.That(party!.PartyList, Is.EquivalentTo(team.Prepend(player)));
            Assert.That(team.Prepend(player).Select(temple.GetTeam), Is.All.EqualTo(IllusionTempleTeam.AlliedForces));
            Assert.That(rivals.Select(temple.GetTeam), Is.All.EqualTo(IllusionTempleTeam.IllusionForces));
            Assert.That(rivals[0].Party!.PartyList, Is.EquivalentTo(rivals));
            Assert.That(temple.AreAllies(player, team[0]), Is.True);
            Assert.That(temple.AreAllies(rivals[0], rivals[1]), Is.True);
            Assert.That(temple.AreAllies(player, rivals[0]), Is.False);
        });

        await temple.Map.RemoveAsync(team[0]).ConfigureAwait(false);
        await temple.Map.RemoveAsync(rivals[0]).ConfigureAwait(false);

        Assert.That(team[0].Party, Is.SameAs(party));
        Assert.That(rivals[0].Party, Is.Null);
        Assert.That(GetGameEndedToken(temple).IsCancellationRequested, Is.False);
    }

    /// <summary>
    /// Tests that both sides are known before the start, so that nobody attacks an ally and everybody respawns at the right place.
    /// </summary>
    [Test]
    public async ValueTask SidesOfPrivateRunAreKnownBeforeTheStartAsync()
    {
        var gameContext = CreateGameContext();
        var player = await CreatePlayerAsync(gameContext, "Hero").ConfigureAwait(false);
        await using var temple = await CreatePrivateRunAsync(gameContext, player).ConfigureAwait(false);
        var rival = await CreateBotAsync(gameContext, "Rival").ConfigureAwait(false);
        temple.AddRival(rival);

        Assert.Multiple(() =>
        {
            Assert.That(GetTeamOf(temple, player), Is.EqualTo(IllusionTempleTeam.AlliedForces));
            Assert.That(GetTeamOf(temple, rival), Is.EqualTo(IllusionTempleTeam.IllusionForces));
            Assert.That(temple.AreAllies(player, rival), Is.False);
        });
    }

    /// <summary>
    /// Tests that the bots don't go on playing without the player.
    /// </summary>
    [Test]
    public async ValueTask PrivateRunEndsWithoutThePlayerAsync()
    {
        var (temple, player, _, _) = await StartPrivateRunAsync().ConfigureAwait(false);
        await using var context = temple.ConfigureAwait(false);
        await SetPlayingStateAsync(temple).ConfigureAwait(false);

        await temple.Map.RemoveAsync(player).ConfigureAwait(false);

        Assert.That(GetGameEndedToken(temple).IsCancellationRequested, Is.True);
    }

    /// <summary>
    /// Tests that the bots only fight while the event runs, even if they have a reason to defend themselves. Otherwise,
    /// the opponents would kill the team of the player while everybody waits to leave.
    /// </summary>
    [Test]
    public async ValueTask BotsStopToFightAfterTheEndAsync()
    {
        var (temple, _, team, rivals) = await StartPrivateRunAsync().ConfigureAwait(false);
        await using var context = temple.ConfigureAwait(false);
        team[0].GameContext.SelfDefenseState[(team[0], rivals[0])] = DateTime.UtcNow.AddMinutes(1);

        var isLegal = new Dictionary<MiniGameState, bool>();
        foreach (var state in new[] { MiniGameState.Closed, MiniGameState.Playing, MiniGameState.Ended })
        {
            await SetPlayingStateAsync(temple, state).ConfigureAwait(false);
            isLegal.Add(state, BotPvpRules.IsLegalPvpTarget(rivals[0], team[0]));
        }

        Assert.That(isLegal, Is.EqualTo(new Dictionary<MiniGameState, bool>
        {
            [MiniGameState.Closed] = false,
            [MiniGameState.Playing] = true,
            [MiniGameState.Ended] = false,
        }));
    }

    /// <summary>
    /// Tests that one bot of each team fetches the relic, that the carrier brings it to its own storage, and that two
    /// opponents go after it.
    /// </summary>
    [Test]
    public async ValueTask BotsShareTheWorkAsync()
    {
        var (temple, _, team, rivals) = await StartPrivateRunAsync().ConfigureAwait(false);
        await using var context = temple.ConfigureAwait(false);
        await AddStoragesAsync(temple).ConfigureAwait(false);
        await SetPlayingStateAsync(temple).ConfigureAwait(false);
        var statue = temple.FreeRelic!;
        await team[1].MoveAsync(new Point((byte)(statue.Position.X + 5), statue.Position.Y)).ConfigureAwait(false);
        await rivals[2].MoveAsync(new Point((byte)(statue.Position.X + 1), statue.Position.Y)).ConfigureAwait(false);

        Assert.That(team.Select(bot => BotTempleHandler.GetGoal(bot, temple)), Is.EqualTo(new[] { null, statue }));
        Assert.That(rivals.Select(bot => BotTempleHandler.GetGoal(bot, temple)), Is.EqualTo(new[] { null, null, statue }));

        await BotTempleHandler.HandleRelicAsync(team[1], temple).ConfigureAwait(false);
        Assert.That(temple.RelicCarrier, Is.Null, "It's too far away.");
        await BotTempleHandler.HandleRelicAsync(rivals[0], temple).ConfigureAwait(false);
        Assert.That(temple.RelicCarrier, Is.Null, "It's not the one which fetches it.");

        await BotTempleHandler.HandleRelicAsync(rivals[2], temple).ConfigureAwait(false);
        Assert.That(temple.RelicCarrier, Is.SameAs(rivals[2]));
        Assert.That(temple.FreeRelic, Is.Null);
        Assert.That(BotTempleHandler.GetGoal(rivals[2], temple), Is.SameAs(temple.GetStorage(IllusionTempleTeam.IllusionForces)));
        Assert.That(rivals.Take(2).Select(bot => BotTempleHandler.GetGoal(bot, temple)), Is.All.Null);
        Assert.That(team.Select(bot => BotTempleHandler.GetGoal(bot, temple)), Is.All.SameAs(rivals[2]));

        var storage = temple.GetStorage(IllusionTempleTeam.IllusionForces)!;
        await rivals[2].MoveAsync(new Point(storage.Position.X, (byte)(storage.Position.Y + 2))).ConfigureAwait(false);
        await BotTempleHandler.HandleRelicAsync(rivals[2], temple).ConfigureAwait(false);

        Assert.That(temple.Score.IllusionForcesScore, Is.EqualTo(1));
        Assert.That(temple.RelicCarrier, Is.Null);
        Assert.That(rivals[2].OpenedNpc, Is.Null);
    }

    /// <summary>
    /// Tests that a bot picks the relic up which a defeated opponent lost.
    /// </summary>
    [Test]
    public async ValueTask BotTakesTheLostRelicAsync()
    {
        var (temple, _, team, rivals) = await StartPrivateRunAsync().ConfigureAwait(false);
        await using var context = temple.ConfigureAwait(false);
        await SetPlayingStateAsync(temple).ConfigureAwait(false);
        await rivals[0].MoveAsync(temple.FreeRelic!.Position).ConfigureAwait(false);
        await BotTempleHandler.HandleRelicAsync(rivals[0], temple).ConfigureAwait(false);
        Assert.That(temple.RelicCarrier, Is.SameAs(rivals[0]));

        await rivals[0].KillInstantlyAsync().ConfigureAwait(false);
        await WaitUntilAsync(() => temple.FreeRelic is DroppedItem).ConfigureAwait(false);
        Assert.That(temple.FreeRelic, Is.InstanceOf<DroppedItem>());

        await team[0].MoveAsync(temple.FreeRelic!.Position).ConfigureAwait(false);
        await BotTempleHandler.HandleRelicAsync(team[0], temple).ConfigureAwait(false);

        Assert.That(temple.RelicCarrier, Is.SameAs(team[0]));
    }

    /// <summary>
    /// Tests that a new statue appears when nobody picks the lost relic up. Otherwise, nobody could score anymore.
    /// </summary>
    [Test]
    public async ValueTask ExpiredRelicComesBackAsync()
    {
        var (temple, player, _, _) = await StartPrivateRunAsync().ConfigureAwait(false);
        await using var context = temple.ConfigureAwait(false);
        await SetPlayingStateAsync(temple).ConfigureAwait(false);
        player.OpenedNpc = (GameLogic.NPC.NonPlayerCharacter)temple.FreeRelic!;
        await temple.TalkToNpcStoneStatueAsync(player).ConfigureAwait(false);
        await player.KillInstantlyAsync().ConfigureAwait(false);
        await WaitUntilAsync(() => temple.FreeRelic is DroppedItem).ConfigureAwait(false);

        await ((DroppedItem)temple.FreeRelic!).ExpireAsync().ConfigureAwait(false);

        Assert.That(temple.FreeRelic, Is.InstanceOf<GameLogic.NPC.NonPlayerCharacter>());
    }

    /// <summary>
    /// Tests that the bot walks to the relic and home again without stopping, and that this ends with the event.
    /// </summary>
    [Test]
    public async ValueTask BotWalksWithTheRelicAsync()
    {
        var (temple, _, team, _) = await StartPrivateRunAsync().ConfigureAwait(false);
        await using var context = temple.ConfigureAwait(false);
        await AddStoragesAsync(temple).ConfigureAwait(false);
        await SetPlayingStateAsync(temple).ConfigureAwait(false);
        var bot = team[0];
        var statue = temple.FreeRelic!;
        await bot.MoveAsync(new Point((byte)(statue.Position.X - 8), statue.Position.Y)).ConfigureAwait(false);
        await using var navigator = new BotNavigator(bot);

        for (var i = 0; i < 20 && temple.RelicCarrier is null; i++)
        {
            Assert.That(await navigator.TryPlayTempleAsync(temple.Map, default).ConfigureAwait(false), Is.True);
            Assert.That(bot.IsOnEventErrand, Is.True);
            await WaitUntilAsync(() => !bot.IsWalking).ConfigureAwait(false);
            await bot.DrainPendingBotActionsAsync().ConfigureAwait(false);
        }

        Assert.That(temple.RelicCarrier, Is.SameAs(bot));
        Assert.That(await navigator.TryPlayTempleAsync(temple.Map, default).ConfigureAwait(false), Is.True);
        Assert.That(bot.WalkTarget, Is.Not.EqualTo(statue.Position));

        await temple.Map.RemoveAsync(bot).ConfigureAwait(false);
        Assert.That(bot.IsOnEventErrand, Is.False);
    }

    /// <summary>
    /// Tests the command from the start: the party comes along, and as many bots of the other camp are the opponents.
    /// The closest level counts, and those which have something else to do stay away.
    /// </summary>
    [Test]
    public async ValueTask CommandBringsEqualOpponentsAsync()
    {
        var environment = BotGuildTestEnvironment.Create();
        var bots = await environment.AddBotsAsync(40, 100, 300).ConfigureAwait(false);
        await environment.UpdateGuildsAsync().ConfigureAwait(false);
        var player = await environment.AddHumanAsync("Hero", 250).ConfigureAwait(false);
        environment.Context.PlugInManager.RegisterPlugIn<IMiniGameContextFactoryPlugIn, IllusionTempleContextFactoryPlugIn>();
        var definition = CreateDefinition(environment.Context, 2);
        definition.GameLevel = 1;
        definition.MinimumCharacterLevel = definition.MinimumSpecialCharacterLevel = 220;
        definition.MaximumCharacterLevel = definition.MaximumSpecialCharacterLevel = 270;
        Mock.Get(environment.Context.Configuration).Setup(configuration => configuration.MiniGameDefinitions).Returns([definition]);
        var party = environment.Context.PartyManager.CreateParty();
        await party.AddAsync(player).ConfigureAwait(false);
        var team = bots.Where(bot => environment.Camps.GetCamp(bot) == BotCamp.Ally).Take(2).ToList();
        foreach (var bot in team)
        {
            bot.IsTeamMember = true;
            await party.AddAsync(bot).ConfigureAwait(false);
        }

        await new IllusionTempleChatCommandPlugIn().HandleCommandAsync(player, "/it").ConfigureAwait(false);

        Assert.That(player.CurrentMiniGame, Is.InstanceOf<IllusionTempleContext>());
        var temple = (IllusionTempleContext)player.CurrentMiniGame!;
        await using var context = temple.ConfigureAwait(false);
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        await WaitUntilAsync(() => temple.PlayerCount == 6 || !DrainAll()).ConfigureAwait(false);

        var rivals = bots.Except(team).Where(bot => ReferenceEquals(bot.CurrentMiniGame, temple)).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(team.Select(bot => bot.CurrentMiniGame), Is.All.SameAs(temple));
            Assert.That(rivals, Has.Count.EqualTo(3));
            Assert.That(rivals.Select(bot => environment.Camps.GetCamp(bot)), Is.All.EqualTo(BotCamp.Enemy));
            Assert.That(rivals.Select(bot => GetTeamOf(temple, bot)), Is.All.EqualTo(IllusionTempleTeam.IllusionForces));
            Assert.That(rivals.Select(bot => Math.Abs(bot.Level - 250)), Is.All.LessThan(40));
            Assert.That(player.Party, Is.SameAs(party));
            Assert.That(party.PartyList, Has.Count.EqualTo(3));
        });

        bool DrainAll()
        {
            foreach (var bot in bots)
            {
                bot.DrainPendingBotActionsAsync().AsTask().Wait();
            }

            return true;
        }
    }

    /// <summary>
    /// Starts a private run of a player with two bots against three others.
    /// </summary>
    private static async ValueTask<(IllusionTempleContext Temple, Player Player, List<OfflinePlayer> Team, List<OfflinePlayer> Rivals)> StartPrivateRunAsync()
    {
        var gameContext = CreateGameContext();
        foreach (var plugIn in new NpcTalkPlugInBase[] { new IllusionTempleStoneStatueTalkPlugIn(), new IllusionTempleAllianceStorageTalkPlugIn(), new IllusionTempleIllusionStorageTalkPlugIn() })
        {
            plugIn.Configuration = new NpcTalkPlugInConfiguration { Npc = new MonsterDefinition { Number = plugIn.DefaultNpcNumber } };
            gameContext.PlugInManager.RegisterPlugInAtPlugInPoint<IPlayerTalkToNpcPlugIn>(plugIn);
        }

        var player = await CreatePlayerAsync(gameContext, "Hero").ConfigureAwait(false);
        var temple = await CreatePrivateRunAsync(gameContext, player).ConfigureAwait(false);
        var party = new PartyManager(5, NullLogger<Party>.Instance).CreateParty();
        await party.AddAsync(player).ConfigureAwait(false);
        await EnterAsync(player).ConfigureAwait(false);

        var team = new List<OfflinePlayer>();
        for (var i = 0; i < 2; i++)
        {
            var bot = await CreateBotAsync(gameContext, $"Team{i}").ConfigureAwait(false);
            bot.IsTeamMember = true;
            await party.AddAsync(bot).ConfigureAwait(false);
            await EnterAsync(bot).ConfigureAwait(false);
            team.Add(bot);
        }

        var rivals = new List<OfflinePlayer>();
        for (var i = 0; i < 3; i++)
        {
            var bot = await CreateBotAsync(gameContext, $"Rival{i}").ConfigureAwait(false);
            temple.AddRival(bot);
            await EnterAsync(bot).ConfigureAwait(false);
            rivals.Add(bot);
        }

        await StartGameAsync(temple, [player, .. team, .. rivals]).ConfigureAwait(false);
        return (temple, player, team, rivals);

        async ValueTask EnterAsync(Player participant)
        {
            Assert.That(await temple.TryEnterAsync(participant).ConfigureAwait(false), Is.EqualTo(EnterResult.Success));
            await participant.WarpToAsync(temple.GetSpawnGate(participant)!).ConfigureAwait(false);
            if (participant is not OfflinePlayer)
            {
                await participant.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
            }
        }
    }

    private static ValueTask<IllusionTempleContext> CreatePrivateRunAsync(IGameContext gameContext, Player player)
        => CreateContextAsync(gameContext, new GameMasterTestRunDefinition(CreateDefinition(gameContext, 2), TimeSpan.FromMinutes(1), true), player);

    private static async ValueTask<OfflinePlayer> CreateBotAsync(IGameContext gameContext, string name)
    {
        var bot = await PlayerTestHelper.CreateOfflineLevelingPlayerAsync(gameContext).ConfigureAwait(false);
        await bot.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        bot.SelectedCharacter!.Name = name;
        bot.Account!.IsBot = true;
        bot.IsAlive = true;
        return bot;
    }

    /// <summary>
    /// Adds the storages, which the event itself adds after the start.
    /// </summary>
    private static async ValueTask AddStoragesAsync(IllusionTempleContext temple)
    {
        foreach (var spawnArea in temple.Map.Definition.MonsterSpawns.Where(spawn => spawn.MonsterDefinition!.Number is AlliedStorageNumber or IllusionStorageNumber).ToList())
        {
            var storage = new GameLogic.NPC.NonPlayerCharacter(spawnArea, spawnArea.MonsterDefinition!, temple.Map);
            storage.Initialize();
            await temple.Map.AddAsync(storage).ConfigureAwait(false);
        }
    }
}
