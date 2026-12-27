// <copyright file="EvolveChatCommandPlugIn.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.PlugIns.ChatCommands;

using System.Runtime.InteropServices;
using MUnique.OpenMU.GameLogic.PlayerActions.Quests;
using MUnique.OpenMU.GameLogic.PlugIns.ChatCommands.Arguments;
using MUnique.OpenMU.PlugIns;

/// <summary>
/// A chat command plugin which changes the class of the character without doing the quests for it.
/// The levels of the quests still count.
/// </summary>
[Guid("7C2F4B1D-9A63-4E0C-B5D8-3F61A0E7C294")]
[PlugIn]
[Display(Name = nameof(PlugInResources.EvolveChatCommandPlugIn_Name), Description = nameof(PlugInResources.EvolveChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(EmptyChatCommandArgs), CharacterStatus.Normal)]
public class EvolveChatCommandPlugIn : ChatCommandPlugInBase<EmptyChatCommandArgs>
{
    private const string Command = "/evolve";

    private readonly ClassChangeAction _classChangeAction = new();

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc/>
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.Normal;

    /// <inheritdoc/>
    protected override async ValueTask DoHandleCommandAsync(Player player, EmptyChatCommandArgs arguments)
    {
        if (player.SelectedCharacter is not { } character)
        {
            return;
        }

        var pointsBefore = character.LevelUpPoints;
        if (await this._classChangeAction.CompleteDueQuestsAsync(player).ConfigureAwait(false) is > 0 and var count)
        {
            await player.ShowLocalizedBlueMessageAsync(
                nameof(PlayerMessage.ClassChangeDoneFormat),
                count,
                character.CharacterClass?.Name.GetTranslation(player.Culture),
                character.LevelUpPoints - pointsBefore).ConfigureAwait(false);
        }

        if (ClassChangeAction.GetNextQuest(player) is { } nextQuest)
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.ClassChangeNextLevelFormat), nextQuest.MinimumCharacterLevel).ConfigureAwait(false);
        }
        else
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.ClassChangeAllDone)).ConfigureAwait(false);
        }
    }
}
