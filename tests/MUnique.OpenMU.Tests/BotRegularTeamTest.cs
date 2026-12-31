// <copyright file="BotRegularTeamTest.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Tests;

using MUnique.OpenMU.GameLogic;
using MUnique.OpenMU.GameLogic.Attributes;
using MUnique.OpenMU.GameLogic.Bots;
using MUnique.OpenMU.GameLogic.Offline;
using MUnique.OpenMU.GameLogic.PlayerActions.Messenger;
using MUnique.OpenMU.GameLogic.PlugIns;
using MUnique.OpenMU.GameLogic.PlugIns.ChatCommands;
using MUnique.OpenMU.Tests.QuestScenarios;

/// <summary>
/// Tests for the regular team of a character.
/// </summary>
[TestFixture]
internal class BotRegularTeamTest
{
    /// <summary>
    /// Tests that the bots of the first call come again at the next one, even when others have a more similar
    /// level then, and that this is also known after a restart of the server.
    /// </summary>
    [Test]
    public async ValueTask RegularsComeFirstAsync()
    {
        await using var scenario = await CreateScenarioAsync(30).ConfigureAwait(false);
        var (_, bots) = await CreateCompanionsAsync(scenario).ConfigureAwait(false);

        var first = await BotTeamHandler.FormAsync(scenario.Player, null).ConfigureAwait(false);
        Assert.That(first.Members, Has.Count.EqualTo(4));
        Assert.That(first.NewRegulars, Is.EquivalentTo(first.Members));
        await BotTeamHandler.DismissAsync(scenario.Player).ConfigureAwait(false);

        foreach (var bot in bots)
        {
            var leaderName = await BotRegularTeam.FindLeaderNameAsync(scenario.GameContext, bot.SelectedCharacter!.Id).ConfigureAwait(false);
            Assert.That(leaderName, Is.EqualTo(first.Members.Contains(bot) ? scenario.Player.Name : null));
        }

        foreach (var level in new[] { 1, 50 })
        {
            scenario.Player.Attributes![Stats.Level] = level;
            var next = await BotTeamHandler.FormAsync(scenario.Player, null).ConfigureAwait(false);
            Assert.That(next.Members, Is.EquivalentTo(first.Members));
            Assert.That(next.NewRegulars, Is.Empty);
            await BotTeamHandler.DismissAsync(scenario.Player).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Tests that a team which was called one by one grows until it's complete, that a substitute doesn't
    /// belong to it, and that the regulars of somebody else don't come.
    /// </summary>
    [Test]
    public async ValueTask SubstitutesAreNoRegularsAsync()
    {
        await using var scenario = await CreateScenarioAsync(30).ConfigureAwait(false);
        var (_, bots) = await CreateCompanionsAsync(scenario).ConfigureAwait(false);
        foreach (var bot in bots.Take(4))
        {
            bot.RegularLeaderName = "Somebody";
        }

        var healer = (await BotTeamHandler.FormAsync(scenario.Player, 1).ConfigureAwait(false)).NewRegulars.Single();
        Assert.That(BotBuild.IsSupportElf(healer), Is.True);
        var team = await BotTeamHandler.FormAsync(scenario.Player, null).ConfigureAwait(false);
        Assert.That(team.NewRegulars, Is.EquivalentTo(team.Members.Skip(1)).And.Exactly(3).Items);
        await BotTeamHandler.DismissAsync(scenario.Player).ConfigureAwait(false);

        healer.IsAlive = false;
        var withSubstitute = await BotTeamHandler.FormAsync(scenario.Player, null).ConfigureAwait(false);
        Assert.That(withSubstitute.Members, Is.SupersetOf(team.NewRegulars).And.Exactly(4).Items);
        Assert.That(withSubstitute.NewRegulars, Is.Empty);
        Assert.That(withSubstitute.Members.Select(bot => bot.RegularLeaderName), Has.None.EqualTo("Somebody"));
    }

    /// <summary>
    /// Tests that somebody else comes after a regular was deleted from the friend list.
    /// </summary>
    [Test]
    public async ValueTask DeletedFriendIsReplacedAsync()
    {
        await using var scenario = await CreateScenarioAsync(30).ConfigureAwait(false);
        await CreateCompanionsAsync(scenario).ConfigureAwait(false);
        var first = await BotTeamHandler.FormAsync(scenario.Player, null).ConfigureAwait(false);
        await BotTeamHandler.DismissAsync(scenario.Player).ConfigureAwait(false);
        var deleted = first.Members[^1];

        await new DeleteFriendAction().DeleteFriendAsync(scenario.Player, deleted.Name).ConfigureAwait(false);
        Assert.That(await BotRegularTeam.FindLeaderNameAsync(scenario.GameContext, deleted.SelectedCharacter!.Id).ConfigureAwait(false), Is.Null);

        var next = await BotTeamHandler.FormAsync(scenario.Player, null).ConfigureAwait(false);
        Assert.That(next.Members, Is.SupersetOf(first.Members.Take(3)).And.Exactly(4).Items);
        Assert.That(next.Members, Does.Not.Contain(deleted));
        Assert.That(next.NewRegulars, Has.Count.EqualTo(1));
    }

    /// <summary>
    /// Tests that the command swaps one regular for somebody of the wanted class, who then belongs to the regular team.
    /// </summary>
    [Test]
    public async ValueTask CommandSwapsARegularAsync()
    {
        await using var scenario = await CreateScenarioAsync(30).ConfigureAwait(false);
        var (_, bots) = await CreateCompanionsAsync(scenario).ConfigureAwait(false);
        var player = scenario.Player;
        var team = (await BotTeamHandler.FormAsync(player, 3).ConfigureAwait(false)).Members;
        var leaving = team[^1];
        var line = bots.Except(team).Select(GetLine).First(line => team.All(bot => GetLine(bot) != line));
        var className = new[] { "wizard", "剑士", "精灵", "魔剑士", "圣导师", "召唤术士", "rf" }.Single(name => CharacterClassNames.Find(name) == line);

        await new TeamChatCommandPlugIn().HandleCommandAsync(player, $"/team swap {leaving.Name} {className}").ConfigureAwait(false);

        var swapped = player.Party!.PartyList.OfType<OfflinePlayer>().ToList();
        Assert.That(swapped, Is.SupersetOf(team.Take(2)).And.Exactly(3).Items);
        Assert.That(swapped, Does.Not.Contain(leaving));
        var joined = swapped.Except(team).Single();
        Assert.That(GetLine(joined), Is.EqualTo(line));
        Assert.That(joined.RegularLeaderName, Is.EqualTo(player.Name));
        Assert.That(leaving.Party, Is.Null);
        Assert.That(leaving.IsTeamMember, Is.False);
        Assert.That(await BotRegularTeam.FindLeaderNameAsync(scenario.GameContext, joined.SelectedCharacter!.Id).ConfigureAwait(false), Is.EqualTo(player.Name));
        Assert.That(await BotRegularTeam.FindLeaderNameAsync(scenario.GameContext, leaving.SelectedCharacter!.Id).ConfigureAwait(false), Is.Null);

        await BotTeamHandler.DismissAsync(player).ConfigureAwait(false);
        Assert.That((await BotTeamHandler.FormAsync(player, 3).ConfigureAwait(false)).Members, Is.EquivalentTo(swapped));

        static byte GetLine(OfflinePlayer bot) => BotBuild.GetLine(bot.SelectedCharacter!.CharacterClass!);
    }

    /// <summary>
    /// Tests that a bot gets its gear when it joins the regular team, and not each time when it comes back.
    /// </summary>
    [Test]
    public async ValueTask GearComesOnceAsync()
    {
        await using var scenario = await CreateScenarioAsync(30).ConfigureAwait(false);
        var (_, bots) = await CreateCompanionsAsync(scenario).ConfigureAwait(false);
        var team = (await BotTeamHandler.FormAsync(scenario.Player, 2).ConfigureAwait(false)).Members;
        Assert.That(bots.Where(bot => bot.IsNewRegular), Is.EquivalentTo(team));
        foreach (var bot in team)
        {
            await bot.DrainPendingBotActionsAsync().ConfigureAwait(false);
        }

        await BotTeamHandler.DismissAsync(scenario.Player).ConfigureAwait(false);
        await BotTeamHandler.FormAsync(scenario.Player, 2).ConfigureAwait(false);
        Assert.That(bots.Where(bot => bot.IsNewRegular), Is.Empty);
        Assert.That(team.Select(bot => bot.PendingBotActions.Count), Is.All.Zero);
    }

    /// <summary>
    /// Tests that the player can ask for an elf who spends nearly all of her points for energy, and that nobody leaves
    /// when there is none.
    /// </summary>
    /// <param name="className">The name of the build.</param>
    [TestCase("纯智力精灵")]
    [TestCase("EE")]
    public async ValueTask CommandBringsAPureSupporterAsync(string className)
    {
        await using var scenario = await CreateScenarioAsync(30).ConfigureAwait(false);
        var elf = scenario.Configuration.CharacterClasses.Single(characterClass => characterClass.Number == BotClassNumbers.FairyElfNumber);
        var names = Enumerable.Range(0, 3000).Select(i => $"Elf{i}").ToList();
        scenario.GameContext.FeaturePlugIns.GetPlugIn<BotFeaturePlugIn>()!.Configuration = new BotConfiguration { RegularTeams = true, CharacterNames = string.Join(' ', names), CharacterNamesPercent = 100 };
        _ = await BotCompanionTest.CreateGeneratorAsync(scenario).ConfigureAwait(false);
        var characters = await new BotGenerator(scenario.GameContext, Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance).EnsureCompanionsAsync(50, 60).ConfigureAwait(false);
        var bots = await BotCompanionTest.SpawnAsync(scenario.GameContext, characters).ConfigureAwait(false);
        var player = scenario.Player;
        var team = (await BotTeamHandler.FormAsync(player, 2).ConfigureAwait(false)).Members;

        await new TeamChatCommandPlugIn().HandleCommandAsync(player, $"/team swap {team[1].Name} {className}").ConfigureAwait(false);

        var joined = player.Party!.PartyList.OfType<OfflinePlayer>().Except(team).Single();
        Assert.That(BotBuild.IsPureSupporter(joined), Is.True);
        Assert.That(joined.IsNewRegular, Is.True);
        Assert.That(team[1].Party, Is.Null);
        Assert.That(BotBuild.IsPureSupporter(elf, joined.Name), Is.True);

        foreach (var bot in bots.Where(bot => bot.RegularLeaderName is null))
        {
            bot.RegularLeaderName = BotBuild.IsPureSupporter(bot) ? "Somebody" : null;
        }

        await new TeamChatCommandPlugIn().HandleCommandAsync(player, $"/team swap {team[0].Name} {className}").ConfigureAwait(false);
        Assert.That(player.Party.PartyList.OfType<OfflinePlayer>(), Is.EquivalentTo(new[] { team[0], joined }));
    }

    /// <summary>
    /// Tests that nobody leaves when nobody can come instead, or when the player made a mistake.
    /// </summary>
    [Test]
    public async ValueTask NobodyLeavesWithoutReplacementAsync()
    {
        await using var scenario = await CreateScenarioAsync(30).ConfigureAwait(false);
        var (_, bots) = await CreateCompanionsAsync(scenario).ConfigureAwait(false);
        var player = scenario.Player;
        var team = (await BotTeamHandler.FormAsync(player, 3).ConfigureAwait(false)).Members;
        var name = team[^1].Name;

        Assert.That((await BotTeamHandler.SwapAsync(player, "Nobody", null).ConfigureAwait(false)).Status, Is.EqualTo(BotTeamStatus.NotInTeam));
        await new TeamChatCommandPlugIn().HandleCommandAsync(player, $"/team swap {name} Dragon").ConfigureAwait(false);
        foreach (var bot in bots.Except(team))
        {
            bot.RegularLeaderName = "Somebody";
        }

        Assert.That((await BotTeamHandler.SwapAsync(player, name, null).ConfigureAwait(false)).Status, Is.EqualTo(BotTeamStatus.NobodyIsFree));
        Assert.That(player.Party!.PartyList.OfType<OfflinePlayer>(), Is.EquivalentTo(team));
        Assert.That(team.Select(bot => bot.RegularLeaderName), Is.All.EqualTo(player.Name));
    }

    /// <summary>
    /// Tests that a regular doesn't outgrow its leader, but catches up while the leader plays without it.
    /// </summary>
    [Test]
    public async ValueTask RegularStaysAtTheLevelOfItsLeaderAsync()
    {
        await using var scenario = await CreateScenarioAsync(30).ConfigureAwait(false);
        await CreateCompanionsAsync(scenario).ConfigureAwait(false);
        var bot = (await BotTeamHandler.FormAsync(scenario.Player, 1).ConfigureAwait(false)).Members[0];
        Assert.That(bot.IsGainingExperience, Is.True, "in the party of its leader");

        await BotTeamHandler.DismissAsync(scenario.Player).ConfigureAwait(false);
        scenario.Player.Attributes![Stats.Level] = bot.Level;
        Assert.That(bot.IsGainingExperience, Is.False, "as strong as its leader");
        scenario.Player.Attributes[Stats.Level] = bot.Level + 1;
        Assert.That(bot.IsGainingExperience, Is.True, "weaker than its leader");
        bot.RegularLeaderName = "Somebody";
        Assert.That(bot.IsGainingExperience, Is.False, "its leader isn't in the game");
    }

    /// <summary>
    /// Tests that other companions take the places of the ones which belong to a regular team.
    /// </summary>
    [Test]
    public async ValueTask RegularsAreReplacedInThePoolAsync()
    {
        Assert.That(BotCompanions.GetMissing(50, 5, [1, 5, 9], 3), Is.EqualTo(new[] { 2 }));
        Assert.That(BotCompanions.GetMissing(50, 5, [1, 5, 9], 6), Is.EqualTo(new[] { 1 }));

        await using var scenario = await CreateScenarioAsync(30).ConfigureAwait(false);
        var (generator, bots) = await CreateCompanionsAsync(scenario).ConfigureAwait(false);
        await BotTeamHandler.FormAsync(scenario.Player, null).ConfigureAwait(false);

        var characters = await generator.EnsureCompanionsAsync(50, bots.Count).ConfigureAwait(false);
        Assert.That(characters, Has.Count.EqualTo(bots.Count + 4));
        Assert.That(await generator.EnsureCompanionsAsync(50, bots.Count).ConfigureAwait(false), Has.Count.EqualTo(bots.Count + 4));
    }

    /// <summary>
    /// Tests that the regulars don't log out over the day, not even while they aren't in the party of their leader.
    /// </summary>
    [Test]
    public async ValueTask RegularsStayOnlineAsync()
    {
        await using var scenario = await CreateScenarioAsync(30).ConfigureAwait(false);
        var (_, bots) = await CreateCompanionsAsync(scenario).ConfigureAwait(false);
        foreach (var bot in bots)
        {
            // The companions always stay online, so this is about the other bots.
            bot.Account!.LoginName = "bot" + bot.Account.LoginName;
        }

        Assert.That(bots.Select(BotManager.CanLogOut), Is.All.True);

        var team = await BotTeamHandler.FormAsync(scenario.Player, null).ConfigureAwait(false);
        await BotTeamHandler.DismissAsync(scenario.Player).ConfigureAwait(false);

        Assert.That(bots.Where(bot => !BotManager.CanLogOut(bot)), Is.EquivalentTo(team.Members).And.Exactly(4).Items);
    }

    /// <summary>
    /// Tests that nobody becomes a friend when the option is off.
    /// </summary>
    [Test]
    public async ValueTask OptionIsOffByDefaultAsync()
    {
        await using var scenario = await CreateScenarioAsync(30).ConfigureAwait(false);
        await CreateCompanionsAsync(scenario).ConfigureAwait(false);
        scenario.GameContext.FeaturePlugIns.GetPlugIn<BotFeaturePlugIn>()!.Configuration = new BotConfiguration();

        var team = await BotTeamHandler.FormAsync(scenario.Player, null).ConfigureAwait(false);

        Assert.That(team.Members, Has.Count.EqualTo(4));
        Assert.That(team.NewRegulars, Is.Empty);
        Assert.That(team.Members.Select(bot => bot.RegularLeaderName), Is.All.Null);
    }

    /// <summary>
    /// Tests that only the regulars come by themselves when their leader enters the game, and that nobody is called
    /// before the player could get the old party back.
    /// </summary>
    [Test]
    public async ValueTask RegularsComeAtLoginAsync()
    {
        await using var scenario = await CreateScenarioAsync(30).ConfigureAwait(false);
        await CreateCompanionsAsync(scenario).ConfigureAwait(false);
        var regulars = (await BotTeamHandler.FormAsync(scenario.Player, 2).ConfigureAwait(false)).Members;
        await BotTeamHandler.DismissAsync(scenario.Player).ConfigureAwait(false);
        var plugIn = await EnterGameAsync(scenario).ConfigureAwait(false);

        await plugIn.UpdateAsync(scenario.GameContext, DateTime.UtcNow).ConfigureAwait(false);
        Assert.That(scenario.Player.Party, Is.Null);

        await plugIn.UpdateAsync(scenario.GameContext, DateTime.UtcNow + RegularTeamAtLoginPlugIn.FirstCallDelay).ConfigureAwait(false);
        Assert.That(scenario.Player.Party?.PartyMaster, Is.SameAs(scenario.Player));
        Assert.That(scenario.Player.Party?.PartyList.Skip(1), Is.EquivalentTo(regulars));
        Assert.That(regulars.Select(bot => bot.IsTeamMember), Is.All.True);

        // They aren't called again, so the player can send them away.
        await BotTeamHandler.DismissAsync(scenario.Player).ConfigureAwait(false);
        await plugIn.UpdateAsync(scenario.GameContext, DateTime.UtcNow + TimeSpan.FromMinutes(1)).ConfigureAwait(false);
        Assert.That(scenario.Player.Party, Is.Null);
    }

    /// <summary>
    /// Tests that a regular which enters the game after its leader comes, too, but not after a long time.
    /// </summary>
    /// <param name="minutes">The number of minutes until the regular is there.</param>
    /// <param name="expectedCount">The expected number of regulars in the party.</param>
    [TestCase(1, 2)]
    [TestCase(10, 1)]
    public async ValueTask LateRegularIsCalledForAWhileAsync(int minutes, int expectedCount)
    {
        await using var scenario = await CreateScenarioAsync(30).ConfigureAwait(false);
        await CreateCompanionsAsync(scenario).ConfigureAwait(false);
        var regulars = (await BotTeamHandler.FormAsync(scenario.Player, 2).ConfigureAwait(false)).Members;
        await BotTeamHandler.DismissAsync(scenario.Player).ConfigureAwait(false);
        var plugIn = await EnterGameAsync(scenario).ConfigureAwait(false);

        regulars[0].IsAlive = false;
        await plugIn.UpdateAsync(scenario.GameContext, DateTime.UtcNow + TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        Assert.That(scenario.Player.Party?.PartyList.Skip(1), Is.EqualTo(new[] { regulars[1] }));

        var later = DateTime.UtcNow + TimeSpan.FromMinutes(minutes);
        await plugIn.UpdateAsync(scenario.GameContext, later - TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        regulars[0].IsAlive = true;
        await plugIn.UpdateAsync(scenario.GameContext, later).ConfigureAwait(false);
        Assert.That(scenario.Player.Party?.PartyList.OfType<BotPlayer>().Count(), Is.EqualTo(expectedCount));
    }

    /// <summary>
    /// Tests that the command to send the team away also stops the call, and that nobody comes to a character without a regular team.
    /// </summary>
    [Test]
    public async ValueTask NobodyComesUnwantedAsync()
    {
        await using var scenario = await CreateScenarioAsync(30).ConfigureAwait(false);
        await CreateCompanionsAsync(scenario).ConfigureAwait(false);
        var plugIn = await EnterGameAsync(scenario).ConfigureAwait(false);
        await plugIn.UpdateAsync(scenario.GameContext, DateTime.UtcNow + TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        Assert.That(scenario.Player.Party, Is.Null);

        await BotTeamHandler.FormAsync(scenario.Player, 2).ConfigureAwait(false);
        await BotTeamHandler.DismissAsync(scenario.Player).ConfigureAwait(false);
        await EnterGameAsync(scenario).ConfigureAwait(false);
        await new TeamChatCommandPlugIn().HandleCommandAsync(scenario.Player, "/team off").ConfigureAwait(false);
        await plugIn.UpdateAsync(scenario.GameContext, DateTime.UtcNow + TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        Assert.That(scenario.Player.Party, Is.Null);
    }

    private static async ValueTask<RegularTeamAtLoginPlugIn> EnterGameAsync(QuestScenario scenario)
    {
        var plugIn = scenario.GameContext.PlugInManager.GetActivePlugInsOf<IPlayerStateChangedPlugIn>().OfType<RegularTeamAtLoginPlugIn>().Single();
        await plugIn.PlayerStateChangedAsync(scenario.Player, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);
        return plugIn;
    }

    private static async ValueTask<QuestScenario> CreateScenarioAsync(short level)
    {
        // The scenarios share their characters, and friends are found by the name.
        var name = Guid.NewGuid().ToString("N")[..10];
        var scenario = await QuestScenario.CreateAsync(BotClassNumbers.DarkKnightNumber, level, character => character.Name = name).ConfigureAwait(false);
        scenario.GameContext.PlayersByCharacterName.TryAdd(name, scenario.Player);
        scenario.GameContext.FeaturePlugIns.GetPlugIn<BotFeaturePlugIn>()!.Configuration = new BotConfiguration { RegularTeams = true };
        await scenario.WarpToAsync(scenario.Configuration.Maps.Single(map => map.Number == 0), 135, 125).ConfigureAwait(false);
        return scenario;
    }

    private static async ValueTask<(BotGenerator Generator, List<BotPlayer> Bots)> CreateCompanionsAsync(QuestScenario scenario)
    {
        var generator = await BotCompanionTest.CreateGeneratorAsync(scenario).ConfigureAwait(false);
        var characters = await generator.EnsureCompanionsAsync(50, 12).ConfigureAwait(false);
        return (generator, await BotCompanionTest.SpawnAsync(scenario.GameContext, characters).ConfigureAwait(false));
    }
}
