// <copyright file="ClassChangeActionTest.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Tests;

using Moq;
using MUnique.OpenMU.DataModel.Configuration;
using MUnique.OpenMU.DataModel.Configuration.Quests;
using MUnique.OpenMU.DataModel.Entities;
using MUnique.OpenMU.GameLogic;
using MUnique.OpenMU.GameLogic.Attributes;
using MUnique.OpenMU.GameLogic.PlayerActions.Quests;
using MUnique.OpenMU.GameLogic.PlugIns.ChatCommands;
using MUnique.OpenMU.GameLogic.Views.Quest;
using BasicModel = MUnique.OpenMU.Persistence.BasicModel;

/// <summary>
/// Tests for the class change without doing the quests, see <see cref="ClassChangeAction"/>.
/// </summary>
[TestFixture]
internal class ClassChangeActionTest
{
    private readonly BasicModel.CharacterClass _bladeMaster = new() { Number = 7, Name = "Blade Master", IsActive = true };

    private readonly BasicModel.CharacterClass _bladeKnight = new() { Number = 6, Name = "Blade Knight", IsActive = true };

    private readonly BasicModel.CharacterClass _darkKnight = new() { Number = 4, Name = "Dark Knight", IsActive = true };

    /// <summary>
    /// Initializes a new instance of the <see cref="ClassChangeActionTest"/> class.
    /// </summary>
    public ClassChangeActionTest()
    {
        this._darkKnight.NextGenerationClass = this._bladeKnight;
        this._bladeKnight.NextGenerationClass = this._bladeMaster;
    }

    /// <summary>
    /// Activates all classes, because the tests share them.
    /// </summary>
    [SetUp]
    public void ActivateClasses()
    {
        this._bladeMaster.IsActive = true;
    }

    /// <summary>
    /// Tests that the quests up to the level of the character are completed, and no others.
    /// </summary>
    /// <param name="level">The level of the character.</param>
    /// <param name="expectedQuests">The expected number of completed quests.</param>
    /// <param name="expectedClass">The number of the expected class.</param>
    /// <param name="expectedPoints">The expected points for the character.</param>
    /// <param name="nextLevel">The level of the next quest; 0, if there is none.</param>
    [TestCase(149, 0, 4, 0, 150)]
    [TestCase(150, 2, 6, 20, 220)]
    [TestCase(219, 2, 6, 20, 220)]
    [TestCase(380, 3, 6, 40, 400)]
    [TestCase(400, 4, 7, 70, 0)]
    public async ValueTask QuestsUpToTheLevelAreCompletedAsync(int level, int expectedQuests, int expectedClass, int expectedPoints, int nextLevel)
    {
        var player = await this.CreatePlayerAsync(level).ConfigureAwait(false);

        var completed = await new ClassChangeAction().CompleteDueQuestsAsync(player).ConfigureAwait(false);

        Assert.That(completed, Is.EqualTo(expectedQuests));
        Assert.That(player.SelectedCharacter!.CharacterClass!.Number, Is.EqualTo(expectedClass));
        Assert.That(player.SelectedCharacter.LevelUpPoints, Is.EqualTo(expectedPoints));
        Assert.That(ClassChangeAction.GetNextQuest(player)?.MinimumCharacterLevel ?? 0, Is.EqualTo(nextLevel));
    }

    /// <summary>
    /// Tests that the rewards are given only once, also when a quest was done at the NPC before.
    /// </summary>
    [Test]
    public async ValueTask FinishedQuestsAreNotRewardedAgainAsync()
    {
        var player = await this.CreatePlayerAsync(150).ConfigureAwait(false);
        var firstQuest = ClassChangeAction.GetNextQuest(player);
        player.SelectedCharacter!.QuestStates.Add(new BasicModel.CharacterQuestState { LastFinishedQuest = firstQuest });
        var action = new ClassChangeAction();

        Assert.That(await action.CompleteDueQuestsAsync(player).ConfigureAwait(false), Is.EqualTo(1));
        Assert.That(await action.CompleteDueQuestsAsync(player).ConfigureAwait(false), Is.Zero);
        Assert.That(player.SelectedCharacter.LevelUpPoints, Is.EqualTo(10));
    }

    /// <summary>
    /// Tests that a quest which is in progress is completed, too, and doesn't stay active.
    /// </summary>
    [Test]
    public async ValueTask StartedQuestIsCompletedAsync()
    {
        var player = await this.CreatePlayerAsync(150).ConfigureAwait(false);
        var state = new BasicModel.CharacterQuestState { ActiveQuest = ClassChangeAction.GetNextQuest(player) };
        player.SelectedCharacter!.QuestStates.Add(state);

        await new ClassChangeAction().CompleteDueQuestsAsync(player).ConfigureAwait(false);

        Assert.That(player.SelectedCharacter.QuestStates, Has.Count.EqualTo(1));
        Assert.That(state.ActiveQuest, Is.Null);
        Assert.That(state.LastFinishedQuest?.Number, Is.EqualTo(1));
        Assert.That(player.SelectedCharacter.CharacterClass, Is.SameAs(this._bladeKnight));
    }

    /// <summary>
    /// Tests that the class doesn't change into an inactive one.
    /// </summary>
    [Test]
    public async ValueTask InactiveClassIsNotReachedAsync()
    {
        this._bladeMaster.IsActive = false;
        var player = await this.CreatePlayerAsync(400).ConfigureAwait(false);

        await new ClassChangeAction().CompleteDueQuestsAsync(player).ConfigureAwait(false);

        Assert.That(player.SelectedCharacter!.CharacterClass, Is.SameAs(this._bladeKnight));
    }

    /// <summary>
    /// Tests that the command completes the quests, and that the client gets the new state of the quests
    /// instead of the response of a completed quest, which would open the window of the quest NPC.
    /// </summary>
    [Test]
    public async ValueTask CommandChangesTheClassAsync()
    {
        var player = await this.CreatePlayerAsync(400).ConfigureAwait(false);

        await new EvolveChatCommandPlugIn().HandleCommandAsync(player, "/evolve").ConfigureAwait(false);

        Assert.That(player.SelectedCharacter!.CharacterClass, Is.SameAs(this._bladeMaster));
        Mock.Get(player.ViewPlugIns.GetPlugIn<IQuestStateResponsePlugIn>()!).Verify(view => view.ShowQuestStateAsync(player.GetQuestState(0)), Times.Once);
        Mock.Get(player.ViewPlugIns.GetPlugIn<IQuestCompletionResponsePlugIn>()!).VerifyNoOtherCalls();
    }

    private async ValueTask<Player> CreatePlayerAsync(int level)
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var npc = new BasicModel.MonsterDefinition();
        npc.Quests.Add(CreateQuest(1, 150, this._darkKnight, 10, QuestRewardType.CharacterEvolutionFirstToSecond));
        npc.Quests.Add(CreateQuest(0, 150, this._darkKnight, 10));
        npc.Quests.Add(new BasicModel.QuestDefinition { Group = 1, Number = 1, MinimumCharacterLevel = 1 });
        var otherNpc = new BasicModel.MonsterDefinition();
        otherNpc.Quests.Add(CreateQuest(6, 400, null, 30, QuestRewardType.CharacterEvolutionSecondToThird));
        otherNpc.Quests.Add(CreateQuest(4, 220, null, 20));
        gameContext.Configuration.Monsters.Add(npc);
        gameContext.Configuration.Monsters.Add(otherNpc);

        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        var character = Mock.Get(player.SelectedCharacter!);
        CharacterClass characterClass = this._darkKnight;
        character.Setup(c => c.CharacterClass).Returns(() => characterClass);
        character.SetupSet(c => c.CharacterClass = It.IsAny<CharacterClass>()).Callback<CharacterClass?>(value => characterClass = value!);
        character.Setup(c => c.QuestStates).Returns(new List<CharacterQuestState>());
        player.Attributes![Stats.Level] = level;
        return player;
    }

    private static BasicModel.QuestDefinition CreateQuest(short number, int level, CharacterClass? qualifiedCharacter, int points, params QuestRewardType[] rewards)
    {
        var quest = new BasicModel.QuestDefinition { Group = 0, Number = number, MinimumCharacterLevel = level, QualifiedCharacter = qualifiedCharacter, IsActive = true };
        quest.RequiredItems.Add(new BasicModel.QuestItemRequirement { MinimumNumber = 1 });
        quest.Rewards.Add(new BasicModel.QuestReward { RewardType = QuestRewardType.LevelUpPoints, Value = points });
        foreach (var reward in rewards)
        {
            quest.Rewards.Add(new BasicModel.QuestReward { RewardType = reward });
        }

        return quest;
    }
}
