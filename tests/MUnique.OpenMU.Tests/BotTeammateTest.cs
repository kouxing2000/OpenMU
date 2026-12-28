// <copyright file="BotTeammateTest.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Tests;

using System.Collections.Concurrent;
using System.ComponentModel.Design;
using System.Globalization;
using System.Threading;
using MUnique.OpenMU.DataModel.Entities;
using MUnique.OpenMU.GameLogic;
using MUnique.OpenMU.GameLogic.Attributes;
using MUnique.OpenMU.GameLogic.Bots;
using MUnique.OpenMU.GameLogic.Bots.Teammates;
using MUnique.OpenMU.GameLogic.Offline;
using MUnique.OpenMU.GameLogic.PlugIns.ChatCommands;
using MUnique.OpenMU.GameLogic.Views;
using MUnique.OpenMU.Persistence;
using MUnique.OpenMU.Persistence.Teammates;
using MUnique.OpenMU.Tests.QuestScenarios;

/// <summary>
/// Tests for the <see cref="AiTeammatePlugIn"/> with a brain which doesn't need a language model.
/// </summary>
[TestFixture]
internal class BotTeammateTest
{
    private readonly ConcurrentBag<string> _names = [];

    /// <summary>
    /// The choices are found by the name, so they have to be forgotten after the test.
    /// </summary>
    [TearDown]
    public void ForgetChoices()
    {
        foreach (var name in this._names)
        {
            BotChoices.Set(name, null);
        }
    }

    /// <summary>
    /// Tests that the teammate answers what the player says, writes down what matters, changes its mind, and still knows
    /// all of that after a restart of the server.
    /// </summary>
    [Test]
    public async ValueTask ItAnswersAndRemembersAsync()
    {
        var brain = new TestBrain();
        var repository = new InMemoryTeammateRepository();
        await using var scenario = await CreateScenarioAsync(brain, repository).ConfigureAwait(false);
        var teammate = (await this.FormTeamAsync(scenario).ConfigureAwait(false))[0];
        await new AdoptChatCommandPlugIn().HandleCommandAsync(scenario.Player, $"/adopt {teammate.Name}").ConfigureAwait(false);
        var hello = await brain.WaitForAsync(TeammateOccasionKind.Adopted).ConfigureAwait(false);
        Assert.That(hello.Situation.Me.Name, Is.EqualTo(teammate.Name));
        Assert.That(hello.Situation.Friend.Name, Is.EqualTo(scenario.Player.Name));
        Assert.That(hello.Instructions, Does.Contain(teammate.Name).And.Contain(scenario.Player.Name).And.Contain("\"say\""));

        var outfit = hello.Situation.Decisions.Single(decision => decision.Name == "outfit");
        var other = outfit.Options.First(option => option.Id != outfit.Current);
        brain.Answer = $$"""{"say": "Fine.", "remember": ["He has a cat"], "choose": {"outfit": "{{other.Id}}", "build": "nonsense", "other": "x"} }""";
        await SayAsync(scenario, "~Try something else, my cat says", ChatMessageType.Party).ConfigureAwait(false);
        var question = await brain.WaitForAsync(TeammateOccasionKind.FriendSpoke).ConfigureAwait(false);
        Assert.That(question.Situation.Occasion, Is.EqualTo(new TeammateOccasion(TeammateOccasionKind.FriendSpoke, "Try something else, my cat says", "party", true)));

        var profile = (await repository.GetProfilesAsync().ConfigureAwait(false)).Single();
        await UntilAsync(async () => (await repository.GetMemoryAsync([profile.Id]).ConfigureAwait(false)).Any(entry => entry.Text == "Fine.")).ConfigureAwait(false);
        var memory = await repository.GetMemoryAsync([profile.Id]).ConfigureAwait(false);
        Assert.That(memory.Select(entry => entry.Kind), Is.SupersetOf(Enum.GetValues<TeammateMemoryKind>()));
        Assert.That(BotStyle.GetOutfitStyle(teammate.Name).ToString().ToLowerInvariant(), Is.EqualTo(other.Id));

        BotChoices.Set(teammate.Name, null);
        var restarted = new AiTeammatePlugIn(brain, repository);
        await restarted.LoadAsync().ConfigureAwait(false);
        Assert.That(BotStyle.GetOutfitStyle(teammate.Name).ToString().ToLowerInvariant(), Is.EqualTo(other.Id));
        var mind = await restarted.GetTeammateAsync(scenario.Player).ConfigureAwait(false);
        Assert.That((await mind!.GetMemoryAsync().ConfigureAwait(false)).Recall("cat", mind.Profile.Id, 10, 20, 8).Notes, Is.EqualTo(new[] { "He has a cat" }));
    }

    /// <summary>
    /// Tests that a teammate can be an old friend of the player, that it knows who that is every time, even when it's adopted
    /// again without the name, and that nothing happens when the brain doesn't know the friend.
    /// </summary>
    [Test]
    public async ValueTask ItIsAnOldFriendAsync()
    {
        var brain = new TestBrain();
        var repository = new InMemoryTeammateRepository();
        await using var scenario = await CreateScenarioAsync(brain, repository).ConfigureAwait(false);
        var teammate = (await this.FormTeamAsync(scenario).ConfigureAwait(false))[0];
        var command = new AdoptChatCommandPlugIn();
        await command.HandleCommandAsync(scenario.Player, $"/adopt {teammate.Name} nobody").ConfigureAwait(false);
        Assert.That(await repository.GetProfilesAsync().ConfigureAwait(false), Is.Empty);

        await command.HandleCommandAsync(scenario.Player, $"/adopt {teammate.Name} {TestBrain.OldFriendName}").ConfigureAwait(false);
        var hello = await brain.WaitForAsync(TeammateOccasionKind.Adopted).ConfigureAwait(false);
        Assert.That(hello.Situation.Memory.Background, Is.EqualTo(TestBrain.OldFriendBackground));
        Assert.That(hello.Situation.Occasion.Text, Does.Contain(scenario.Player.Name));
        Assert.That(hello.Instructions, Does.Contain("memory.background"));

        await command.HandleCommandAsync(scenario.Player, "/adopt off").ConfigureAwait(false);
        await command.HandleCommandAsync(scenario.Player, $"/adopt {teammate.Name}").ConfigureAwait(false);
        var profile = (await repository.GetProfilesAsync().ConfigureAwait(false)).Single();
        Assert.That((profile.IsActive, profile.OldFriendName, profile.Background), Is.EqualTo((true, TestBrain.OldFriendName, TestBrain.OldFriendBackground)));
    }

    /// <summary>
    /// Tests that the teammate greets the player when the team comes back, also right after a restart of the server.
    /// </summary>
    [Test]
    public async ValueTask ItGreetsWhenTheTeamComesBackAsync()
    {
        var brain = new TestBrain();
        var repository = new InMemoryTeammateRepository();
        await using var scenario = await CreateScenarioAsync(brain, repository).ConfigureAwait(false);
        var teammate = (await this.FormTeamAsync(scenario).ConfigureAwait(false))[0];
        AiTeammatePlugIn.Get(scenario.GameContext)!.Configuration = new AiTeammateConfiguration { RemarkInterval = TimeSpan.FromTicks(1) };
        await AdoptAsync(scenario, teammate).ConfigureAwait(false);
        await brain.WaitForAsync(TeammateOccasionKind.Adopted).ConfigureAwait(false);

        Assert.That(await BotTeamHandler.DismissAsync(scenario.Player).ConfigureAwait(false), Is.True);
        Assert.That((await BotTeamHandler.FormAsync(scenario.Player, null, true).ConfigureAwait(false)).Members, Does.Contain(teammate));
        await brain.WaitForAsync(TeammateOccasionKind.MetAgain).ConfigureAwait(false);

        var otherBrain = new TestBrain();
        new AiTeammatePlugIn(otherBrain, repository).BotJoinedParty(teammate, scenario.Player);
        await otherBrain.WaitForAsync(TeammateOccasionKind.MetAgain).ConfigureAwait(false);
    }

    /// <summary>
    /// Tests that the other bots leave the answer to the teammate, unless the player talks to them, and that everything is
    /// like before as long as there is no brain.
    /// </summary>
    [Test]
    public async ValueTask OnlyOneAnswersAsync()
    {
        var brain = new TestBrain();
        await using var scenario = await CreateScenarioAsync(brain, new InMemoryTeammateRepository()).ConfigureAwait(false);
        var team = await this.FormTeamAsync(scenario).ConfigureAwait(false);
        Assert.That(AiTeammatePlugIn.WillAnswer(scenario.Player, "hello", ChatMessageType.Party), Is.False);

        await AdoptAsync(scenario, team[0]).ConfigureAwait(false);
        await brain.WaitForAsync(TeammateOccasionKind.Adopted).ConfigureAwait(false);
        Assert.That(AiTeammatePlugIn.WillAnswer(scenario.Player, "hello", ChatMessageType.Party), Is.True);
        Assert.That(AiTeammatePlugIn.WillAnswer(scenario.Player, $"hello {team[1].Name}", ChatMessageType.Party), Is.False);
        Assert.That(AiTeammatePlugIn.WillAnswer(scenario.Player, $"hello {team[1].Name} and {team[0].Name}", ChatMessageType.Party), Is.True);
        Assert.That(AiTeammatePlugIn.WillAnswer(scenario.Player, "hello", ChatMessageType.Guild), Is.False);
        Assert.That(team.Select(AiTeammatePlugIn.SpeaksForItself), Is.EqualTo(new[] { true, false }));

        brain.IsBroken = true;
        await SayAsync(scenario, "Are you there?", ChatMessageType.Party).ConfigureAwait(false);
        await brain.WaitForAsync(TeammateOccasionKind.FriendSpoke).ConfigureAwait(false);
        await UntilAsync(() => ValueTask.FromResult(!AiTeammatePlugIn.SpeaksForItself(team[0]))).ConfigureAwait(false);
        Assert.That(AiTeammatePlugIn.WillAnswer(scenario.Player, "hello", ChatMessageType.Party), Is.False);
    }

    /// <summary>
    /// Tests that a player has one teammate at a time, that only a bot of the party can become one, and that an old friend
    /// still remembers everything.
    /// </summary>
    [Test]
    public async ValueTask OldFriendsComeBackAsync()
    {
        var brain = new TestBrain();
        var repository = new InMemoryTeammateRepository();
        await using var scenario = await CreateScenarioAsync(brain, repository).ConfigureAwait(false);
        var plugIn = AiTeammatePlugIn.Get(scenario.GameContext)!;
        var team = await this.FormTeamAsync(scenario).ConfigureAwait(false);
        Assert.That(await plugIn.AdoptAsync(scenario.Player, "Nobody").ConfigureAwait(false), Is.Null);
        Assert.That(await plugIn.AdoptAsync(scenario.Player, scenario.Player.Name).ConfigureAwait(false), Is.Null);

        var first = await AdoptAsync(scenario, team[0]).ConfigureAwait(false);
        var second = await AdoptAsync(scenario, team[1]).ConfigureAwait(false);
        Assert.That(second.Profile.TeammateId, Is.EqualTo(team[1].SelectedCharacter!.Id));
        Assert.That(first.Profile.IsActive, Is.False);

        await new AdoptChatCommandPlugIn().HandleCommandAsync(scenario.Player, "/adopt off").ConfigureAwait(false);
        Assert.That(await plugIn.GetTeammateAsync(scenario.Player).ConfigureAwait(false), Is.Null);
        Assert.That(await AdoptAsync(scenario, team[0]).ConfigureAwait(false), Is.SameAs(first));
        Assert.That(await repository.GetProfilesAsync().ConfigureAwait(false), Has.Count.EqualTo(2));
    }

    /// <summary>
    /// Tests that an old friend can be another bot the next time without forgetting anything, and that one bot which is several
    /// old friends doesn't mix them up.
    /// </summary>
    [Test]
    public async ValueTask OldFriendKnowsEverythingWithAnotherCharacterAsync()
    {
        var brain = new TestBrain();
        await using var scenario = await CreateScenarioAsync(brain, new InMemoryTeammateRepository()).ConfigureAwait(false);
        var plugIn = AiTeammatePlugIn.Get(scenario.GameContext)!;
        var team = await this.FormTeamAsync(scenario).ConfigureAwait(false);
        var (ming, hong) = (new OldFriend("Ming", "He is Ming."), new OldFriend("Hong", "She is Hong."));
        var account = scenario.Player.PersistenceContext.CreateNew<Account>();
        account.LoginName = "ming_and_me";
        scenario.Player.Account = account;

        await plugIn.AdoptAsync(scenario.Player, team[0].Name, ming).ConfigureAwait(false);
        await SayAsync(scenario, "my cat is called Bean", ChatMessageType.Party).ConfigureAwait(false);
        await brain.WaitForAsync(TeammateOccasionKind.FriendSpoke).ConfigureAwait(false);

        var asOther = await AdoptAndGreetAsync(team[1], ming).ConfigureAwait(false);
        Assert.That(asOther.Memory.Background, Is.EqualTo(ming.Background));
        var line = asOther.Memory.Recent.Single(l => l.Text == "my cat is called Bean");
        Assert.That((line.MyCharacter, line.FriendCharacter), Is.EqualTo((team[0].Name, (string?)null)));
        Assert.That(asOther.Memory.Recent[^1].Text, Does.Contain(team[1].Name).And.Contain(asOther.Me.Class), "It knows that it has another character now.");
        Assert.That(asOther.Occasion.Text, Does.Not.Contain("long time"));

        var somebodyElse = await AdoptAndGreetAsync(team[0], hong).ConfigureAwait(false);
        Assert.That(somebodyElse.Memory.Background, Is.EqualTo(hong.Background));
        Assert.That(somebodyElse.Memory.Recent.Select(l => l.Text), Has.None.Contain("Bean"));

        // Without a name, it's who it was the last time.
        var again = await AdoptAndGreetAsync(team[0], null).ConfigureAwait(false);
        Assert.That(again.Memory.Background, Is.EqualTo(hong.Background));
        var back = await AdoptAndGreetAsync(team[0], ming).ConfigureAwait(false);
        Assert.That(back.Memory.Recent.Single(l => l.Text == "my cat is called Bean").MyCharacter, Is.Null);
        Assert.That((await plugIn.GetTeammateAsync(scenario.Player).ConfigureAwait(false))!.Profile.OldFriendName, Is.EqualTo("Ming"));

        async ValueTask<TeammateSituation> AdoptAndGreetAsync(OfflinePlayer teammate, OldFriend? oldFriend)
        {
            var count = brain.Kinds.Count(kind => kind == TeammateOccasionKind.Adopted);
            teammate.Attributes![Stats.CurrentHealth] = 1; // It says hello even in the middle of a fight.
            Assert.That(await plugIn.AdoptAsync(scenario.Player, teammate.Name, oldFriend).ConfigureAwait(false), Is.SameAs(teammate));
            await UntilAsync(() => ValueTask.FromResult(brain.Kinds.Count(kind => kind == TeammateOccasionKind.Adopted) > count)).ConfigureAwait(false);
            return (await brain.WaitForAsync(TeammateOccasionKind.Adopted).ConfigureAwait(false)).Situation;
        }
    }

    /// <summary>
    /// Tests that the teammate follows what somebody changes in the repository, while the game is running: it forgets a deleted
    /// entry without losing the thread, becomes an ordinary bot, comes back, and is gone when it was deleted.
    /// </summary>
    [Test]
    public async ValueTask ItFollowsTheRepositoryAsync()
    {
        var brain = new TestBrain();
        var repository = new CopyingTeammateRepository();
        await using var scenario = await CreateScenarioAsync(brain, repository).ConfigureAwait(false);
        var plugIn = AiTeammatePlugIn.Get(scenario.GameContext)!;
        var teammate = (await this.FormTeamAsync(scenario).ConfigureAwait(false))[0];
        var mind = await AdoptAsync(scenario, teammate).ConfigureAwait(false);
        await SayAsync(scenario, "my cat is called Bean", ChatMessageType.Party).ConfigureAwait(false);
        await SayAsync(scenario, "I like tea", ChatMessageType.Party).ConfigureAwait(false);
        await brain.WaitForAsync(TeammateOccasionKind.FriendSpoke).ConfigureAwait(false);

        var wrong = (await repository.GetMemoryAsync([mind.Profile.Id]).ConfigureAwait(false)).Single(entry => entry.Text.Contains("Bean", StringComparison.Ordinal));
        Assert.That(await repository.DeleteMemoryAsync(wrong.Id).ConfigureAwait(false), Is.True);
        await plugIn.ReloadAsync().ConfigureAwait(false);
        Assert.That(await plugIn.GetTeammateAsync(scenario.Player).ConfigureAwait(false), Is.SameAs(mind));
        var memory = await mind.GetMemoryAsync().ConfigureAwait(false);
        Assert.That(memory.Recall("cat tea", mind.Profile.Id, 10, 10, 10).Recent.Select(line => line.Text), Has.Some.EqualTo("I like tea").And.None.Contain("Bean"));

        var choices = new BotChoices { TwoWeapons = true };
        BotChoices.Set(teammate.Name, choices);
        var stored = (await repository.GetProfilesAsync().ConfigureAwait(false)).Single();
        (stored.IsActive, stored.Choices) = (false, TeammateMind.WriteChoices(choices));
        await repository.SaveProfileAsync(stored).ConfigureAwait(false);
        await plugIn.ReloadAsync().ConfigureAwait(false);
        Assert.That(await plugIn.GetTeammateAsync(scenario.Player).ConfigureAwait(false), Is.Null);
        Assert.That(BotChoices.Get(teammate.Name), Is.EqualTo(choices));
        Assert.That(await AdoptAsync(scenario, teammate).ConfigureAwait(false), Is.SameAs(mind));

        await repository.DeleteProfilesAsync([mind.Profile.Id]).ConfigureAwait(false);
        await plugIn.ReloadAsync().ConfigureAwait(false);
        await mind.RememberEventAsync("too late").ConfigureAwait(false);
        Assert.That(await plugIn.GetTeammateAsync(scenario.Player).ConfigureAwait(false), Is.Null);
        Assert.That(AiTeammatePlugIn.WillAnswer(scenario.Player, "hello", ChatMessageType.Party), Is.False);
        Assert.That(BotChoices.Get(teammate.Name), Is.EqualTo(new BotChoices()));
        Assert.That(await repository.GetMemorySummariesAsync().ConfigureAwait(false), Is.Empty);
    }

    /// <summary>
    /// Tests that an old friend can be called back when only the game still knows this friend, e.g. after an import on
    /// another computer, but that nobody else's friends are found.
    /// </summary>
    [Test]
    public async ValueTask OldFriendComesBackWithoutTheBrainKnowingItAsync()
    {
        var brain = new TestBrain();
        var repository = new InMemoryTeammateRepository();
        await using var scenario = await CreateScenarioAsync(brain, repository).ConfigureAwait(false);
        var plugIn = AiTeammatePlugIn.Get(scenario.GameContext)!;
        var teammate = (await this.FormTeamAsync(scenario).ConfigureAwait(false))[0];
        scenario.Player.Account = scenario.Player.PersistenceContext.CreateNew<Account>();
        await plugIn.LoadAsync().ConfigureAwait(false);
        await repository.AddAsync(
            [
                CreateProfile("Hong", scenario.Player.Account.GetId()),
                CreateProfile("Stranger", Guid.NewGuid()),
            ],
            []).ConfigureAwait(false);
        await plugIn.ReloadAsync().ConfigureAwait(false);

        var command = new AdoptChatCommandPlugIn();
        await command.HandleCommandAsync(scenario.Player, $"/adopt {teammate.Name} stranger").ConfigureAwait(false);
        Assert.That(await plugIn.GetTeammateAsync(scenario.Player).ConfigureAwait(false), Is.Null);

        await command.HandleCommandAsync(scenario.Player, $"/adopt {teammate.Name} hong").ConfigureAwait(false);
        var hello = await brain.WaitForAsync(TeammateOccasionKind.Adopted).ConfigureAwait(false);
        Assert.That(hello.Situation.Memory.Background, Is.EqualTo("About Hong"));
        Assert.That((await plugIn.GetTeammateAsync(scenario.Player).ConfigureAwait(false))!.Profile.OldFriendName, Is.EqualTo("Hong"));

        static TeammateProfile CreateProfile(string name, Guid accountId) => new()
        {
            TeammateId = Guid.NewGuid(),
            FriendId = Guid.NewGuid(),
            FriendAccountId = accountId,
            OldFriendName = name,
            Background = $"About {name}",
        };
    }

    /// <summary>
    /// Tests that the teammate doesn't comment on everything: it says something about an event only after some time, but it
    /// remembers the milestones.
    /// </summary>
    [Test]
    public async ValueTask ItDoesNotTalkTooMuchAsync()
    {
        var brain = new TestBrain();
        var repository = new InMemoryTeammateRepository();
        await using var scenario = await CreateScenarioAsync(brain, repository).ConfigureAwait(false);
        var plugIn = AiTeammatePlugIn.Get(scenario.GameContext)!;
        var teammate = (await this.FormTeamAsync(scenario).ConfigureAwait(false))[0];
        var mind = await AdoptAsync(scenario, teammate).ConfigureAwait(false);
        await brain.WaitForAsync(TeammateOccasionKind.Adopted).ConfigureAwait(false);

        scenario.Player.Attributes![Stats.Level] = 50;
        plugIn.CharacterLeveledUp(scenario.Player);
        await UntilAsync(async () => (await repository.GetMemoryAsync([mind.Profile.Id]).ConfigureAwait(false)).Any(entry => entry.Text.Contains("50", StringComparison.Ordinal))).ConfigureAwait(false);
        await SayAsync(scenario, "hi", ChatMessageType.Party).ConfigureAwait(false);
        await brain.WaitForAsync(TeammateOccasionKind.FriendSpoke).ConfigureAwait(false);
        Assert.That(brain.Kinds, Is.EqualTo(new[] { TeammateOccasionKind.Adopted, TeammateOccasionKind.FriendSpoke }));
        Assert.That(mind.IsTooQuiet(TimeSpan.FromMinutes(10)), Is.False);
        Assert.That(mind.IsTooQuiet(TimeSpan.Zero), Is.False);
    }

    /// <summary>
    /// Tests that every option of every decision works for the bots of all classes and levels, and that the bot then really
    /// follows it.
    /// </summary>
    [Test]
    public async ValueTask EveryOptionWorksAsync()
    {
        await using var scenario = await CreateScenarioAsync(new TestBrain(), new InMemoryTeammateRepository()).ConfigureAwait(false);
        var generator = await BotCompanionTest.CreateGeneratorAsync(scenario).ConfigureAwait(false);
        var bots = await BotCompanionTest.SpawnAsync(scenario.GameContext, await generator.EnsureCompanionsAsync(400, 14).ConfigureAwait(false)).ConfigureAwait(false);
        var offered = new HashSet<string>();
        foreach (var bot in bots.DistinctBy(bot => (bot.SelectedCharacter!.CharacterClass, BotBuild.GetVariant(bot.Name))))
        {
            this._names.Add(bot.Name);
            var characterClass = bot.SelectedCharacter!.CharacterClass!;
            foreach (var decision in TeammateDecisions.GetAll(bot, [], CultureInfo.GetCultureInfo("zh-CN")))
            {
                offered.Add(decision.Name);
                Assert.That(decision.Options.Select(option => option.Id), Is.Unique);
                Assert.That(decision.Options.Select(option => option.Text), Is.Unique, decision.Name);
                Assert.That(decision.Options.Select(option => option.Text), Is.All.Not.Empty, decision.Name);
                Assert.That(decision.Title, Does.Not.Contain("AiTeammate_"));
                Assert.That(decision.Name != "armor_set" || decision.Options.All(option => !option.Text.Contains("Helm") && !option.Text.Contains("Armor")), "It's the name of the set, not of a part.");
                Assert.That(decision.Current is null || decision.Options.Any(option => option.Id == decision.Current), decision.Name);
                Assert.That(TeammateDecisions.Decide(new BotChoices(), decision, "x"), Is.Null);
                foreach (var option in decision.Options.Where(option => option.Id != decision.Current))
                {
                    BotChoices.Set(bot.Name, TeammateDecisions.Decide(BotChoices.Get(bot.Name), decision, option.Id));
                    var changed = TeammateDecisions.GetAll(bot, [], CultureInfo.InvariantCulture).Single(d => d.Name == decision.Name);
                    Assert.That(changed.Current, Is.EqualTo(option.Id), $"{characterClass.Name} {decision.Name}");
                    Assert.That(BotProgression.GetStatWeights(characterClass, bot.Name).Sum(share => share.Weight), Is.EqualTo(100));
                }

                BotChoices.Set(bot.Name, null);
            }
        }

        Assert.That(offered, Is.EquivalentTo(new[] { "build", "weapons", "outfit", "armor_set", "jewelry" }));
    }

    private static ValueTask<QuestScenario> CreateScenarioAsync(ITeammateBrain brain, ITeammateRepository repository)
    {
        var services = new ServiceContainer();
        services.AddService(typeof(ITeammateBrain), brain);
        services.AddService(typeof(ITeammateRepository), repository);
        return CreateScenarioAsync(services);
    }

    private static async ValueTask<QuestScenario> CreateScenarioAsync(IServiceProvider services)
    {
        var name = Guid.NewGuid().ToString("N")[..10];
        var scenario = await QuestScenario.CreateAsync(BotClassNumbers.DarkKnightNumber, 30, character => character.Name = name, services: services).ConfigureAwait(false);
        scenario.GameContext.PlayersByCharacterName.TryAdd(name, scenario.Player);
        scenario.GameContext.FeaturePlugIns.GetPlugIn<BotFeaturePlugIn>()!.Configuration = new BotConfiguration { RegularTeams = true };
        await scenario.WarpToAsync(scenario.Configuration.Maps.Single(map => map.Number == 0), 135, 125).ConfigureAwait(false);
        return scenario;
    }

    private static ValueTask SayAsync(QuestScenario scenario, string text, ChatMessageType channel)
        => AiTeammatePlugIn.Get(scenario.GameContext)!.ChatMessageSentAsync(scenario.Player, text, channel, null);

    private static async ValueTask<TeammateMind> AdoptAsync(QuestScenario scenario, OfflinePlayer teammate)
    {
        var plugIn = AiTeammatePlugIn.Get(scenario.GameContext)!;
        Assert.That(await plugIn.AdoptAsync(scenario.Player, teammate.Name.ToUpperInvariant()).ConfigureAwait(false), Is.SameAs(teammate));
        return (await plugIn.GetTeammateAsync(scenario.Player).ConfigureAwait(false))!;
    }

    private static async ValueTask UntilAsync(Func<ValueTask<bool>> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        while (!await condition().ConfigureAwait(false))
        {
            await Task.Delay(20, timeout.Token).ConfigureAwait(false);
        }
    }

    private async ValueTask<List<OfflinePlayer>> FormTeamAsync(QuestScenario scenario)
    {
        var generator = await BotCompanionTest.CreateGeneratorAsync(scenario).ConfigureAwait(false);
        await BotCompanionTest.SpawnAsync(scenario.GameContext, await generator.EnsureCompanionsAsync(50, 12).ConfigureAwait(false)).ConfigureAwait(false);
        var team = await BotTeamHandler.FormAsync(scenario.Player, 2).ConfigureAwait(false);
        Assert.That(team.Members, Has.Count.EqualTo(2));
        foreach (var member in team.Members)
        {
            this._names.Add(member.Name);
        }

        return team.Members.OfType<OfflinePlayer>().ToList();
    }

    /// <summary>
    /// A repository which returns copies of the profiles, like a database.
    /// </summary>
    private sealed class CopyingTeammateRepository : ITeammateRepository
    {
        private readonly InMemoryTeammateRepository _repository = new();

        public async ValueTask<IReadOnlyList<TeammateProfile>> GetProfilesAsync(CancellationToken cancellationToken = default)
            => (await this._repository.GetProfilesAsync(cancellationToken).ConfigureAwait(false)).Select(Copy).ToList();

        public ValueTask SaveProfileAsync(TeammateProfile profile, CancellationToken cancellationToken = default)
            => this._repository.SaveProfileAsync(Copy(profile), cancellationToken);

        public ValueTask<IReadOnlyList<TeammateMemoryEntry>> GetMemoryAsync(IReadOnlyCollection<Guid> profileIds, CancellationToken cancellationToken = default)
            => this._repository.GetMemoryAsync(profileIds, cancellationToken);

        public ValueTask AddMemoryAsync(TeammateMemoryEntry entry, CancellationToken cancellationToken = default)
            => this._repository.AddMemoryAsync(entry, cancellationToken);

        public ValueTask<IReadOnlyList<TeammateMemorySummary>> GetMemorySummariesAsync(CancellationToken cancellationToken = default)
            => this._repository.GetMemorySummariesAsync(cancellationToken);

        public ValueTask AddAsync(IReadOnlyCollection<TeammateProfile> profiles, IReadOnlyCollection<TeammateMemoryEntry> memory, CancellationToken cancellationToken = default)
            => this._repository.AddAsync(profiles, memory, cancellationToken);

        public ValueTask DeleteProfilesAsync(IReadOnlyCollection<Guid> profileIds, CancellationToken cancellationToken = default)
            => this._repository.DeleteProfilesAsync(profileIds, cancellationToken);

        public ValueTask<bool> DeleteMemoryAsync(long entryId, CancellationToken cancellationToken = default)
            => this._repository.DeleteMemoryAsync(entryId, cancellationToken);

        private static TeammateProfile Copy(TeammateProfile profile)
            => System.Text.Json.JsonSerializer.Deserialize<TeammateProfile>(System.Text.Json.JsonSerializer.Serialize(profile))!;
    }

    private sealed class TestBrain : ITeammateBrain
    {
        public const string OldFriendName = "小明";

        public const string OldFriendBackground = "His real name is Wang Ming. He played a wizard called {Merlin}.";

        private readonly ConcurrentQueue<(string Instructions, TeammateSituation Situation)> _thoughts = new();

        public string Answer { get; set; } = "{}";

        public bool IsBroken { get; set; }

        public IEnumerable<string> Kinds => this._thoughts.Select(thought => thought.Situation.Occasion.Kind);

        public ValueTask<string> ThinkAsync(Uri address, string instructions, TeammateSituation situation, CancellationToken cancellationToken)
        {
            this._thoughts.Enqueue((instructions, situation));
            return this.IsBroken ? throw new InvalidOperationException("No brain.") : ValueTask.FromResult(this.Answer);
        }

        public ValueTask<string?> GetFriendAsync(Uri address, string name, CancellationToken cancellationToken)
            => ValueTask.FromResult(name == OldFriendName ? OldFriendBackground : null);

        public ValueTask CheckAsync(Uri address, CancellationToken cancellationToken) => ValueTask.CompletedTask;

        public async ValueTask<(string Instructions, TeammateSituation Situation)> WaitForAsync(string kind)
        {
            await UntilAsync(() => ValueTask.FromResult(this.Kinds.Contains(kind))).ConfigureAwait(false);
            return this._thoughts.Last(thought => thought.Situation.Occasion.Kind == kind);
        }
    }
}
