// <copyright file="ClassChangeAction.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.PlayerActions.Quests;

using MUnique.OpenMU.DataModel.Configuration.Quests;
using MUnique.OpenMU.GameLogic.Views.Quest;

/// <summary>
/// A player action which completes the class change quests for which the level of the player is high enough,
/// without their items, monster kills and costs. The rewards are the same as when the quests are done.
/// </summary>
public class ClassChangeAction
{
    /// <summary>
    /// The group of the class change quests.
    /// </summary>
    private const short ClassChangeQuestGroup = 0;

    /// <summary>
    /// Gets the class change quest which comes next for the character.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <returns>The next quest, regardless of its level; <c>null</c>, if the character has done all, or has its last class already.</returns>
    public static QuestDefinition? GetNextQuest(Player player)
    {
        if (player.SelectedCharacter?.CharacterClass is not { NextGenerationClass: not null } characterClass)
        {
            return null;
        }

        var lastFinishedNumber = player.GetQuestState(ClassChangeQuestGroup)?.LastFinishedQuest?.Number ?? -1;
        return player.GameContext.Configuration.Monsters
            .SelectMany(monster => monster.Quests)
            .Where(quest => quest.Group == ClassChangeQuestGroup && quest.Number > lastFinishedNumber && quest.IsActive)
            .Where(quest => quest.QualifiedCharacter is null || Equals(quest.QualifiedCharacter, characterClass))
            .Where(quest => quest.HasAvailableRewards() && !quest.EvolvesIntoInactiveClass(player))
            .MinBy(quest => quest.Number);
    }

    /// <summary>
    /// Completes all class change quests for which the level of the player is high enough, one after another.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <returns>The number of completed quests.</returns>
    public async ValueTask<int> CompleteDueQuestsAsync(Player player)
    {
        var count = 0;
        while (GetNextQuest(player) is { } quest && quest.MinimumCharacterLevel <= player.Level)
        {
            var questState = player.GetQuestState(ClassChangeQuestGroup);
            if (questState is null)
            {
                questState = player.PersistenceContext.CreateNew<CharacterQuestState>();
                questState.Group = ClassChangeQuestGroup;
                player.SelectedCharacter!.QuestStates.Add(questState);
            }

            // The view of the rewards reads the level of the active quest.
            await questState.ClearAsync(player.PersistenceContext).ConfigureAwait(false);
            questState.ActiveQuest = quest;
            foreach (var reward in quest.Rewards)
            {
                await QuestCompletionAction.AddRewardAsync(player, reward, quest).ConfigureAwait(false);
            }

            questState.LastFinishedQuest = quest;
            questState.ActiveQuest = null;
            count++;
        }

        if (count > 0)
        {
            // Not the response of a completed quest: the client would open the window of the quest NPC for it.
            await player.InvokeViewPlugInAsync<IQuestStateResponsePlugIn>(p => p.ShowQuestStateAsync(player.GetQuestState(ClassChangeQuestGroup))).ConfigureAwait(false);
        }

        return count;
    }
}
