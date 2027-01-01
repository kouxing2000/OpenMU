// <copyright file="GuildWarChatCommandPlugIn.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.PlugIns.ChatCommands;

using System.Runtime.InteropServices;
using MUnique.OpenMU.GameLogic.Bots;
using MUnique.OpenMU.GameLogic.PlayerActions.Guild;
using MUnique.OpenMU.GameLogic.PlugIns.ChatCommands.Arguments;
using MUnique.OpenMU.Interfaces;
using MUnique.OpenMU.PlugIns;

/// <summary>
/// A chat command plugin which handles guild war requests. Without the name of a guild, the war is against the bots of
/// the enemy camp, and a player who is no guild master becomes the leader of the ally camp before.
/// </summary>
[Guid("12A6E159-0D5E-44DE-8CF8-012A7278D42C")]
[PlugIn]
[Display(Name = nameof(PlugInResources.GuildWarChatCommandPlugIn_Name), Description = nameof(PlugInResources.GuildWarChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(GuildWarWithBotsChatCommandArgs), CharacterStatus.Normal)]
public class GuildWarChatCommandPlugIn : ChatCommandPlugInBase<GuildWarWithBotsChatCommandArgs>
{
    private const string Command = "/war";

    private readonly GuildWarRequestAction _action = new();

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc/>
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.Normal;

    /// <inheritdoc />
    protected override async ValueTask DoHandleCommandAsync(Player player, GuildWarWithBotsChatCommandArgs arguments)
    {
        if (!string.IsNullOrWhiteSpace(arguments.GuildName))
        {
            await this._action.RequestWarAsync(player, arguments.GuildName).ConfigureAwait(false);
            return;
        }

        if (player.GuildStatus is not { Position: GuildPosition.GuildMaster }
            && !await LeaderChatCommandPlugIn.TakeOverAsync(player).ConfigureAwait(false))
        {
            // The player knows the reason already.
            return;
        }

        if (GetOpponent(player) is not { } opponent)
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.GuildWarWithoutOpponents)).ConfigureAwait(false);
            return;
        }

        await this._action.RequestWarAsync(player, opponent.Name).ConfigureAwait(false);
    }

    /// <summary>
    /// Gets the guild which leads the enemy camp. The other guilds of its alliance fight, too.
    /// </summary>
    private static BotGuild? GetOpponent(Player player)
    {
        if (BotCamps.Get(player.GameContext) is not { } camps)
        {
            return null;
        }

        var guilds = camps.GetGuilds(BotCamp.Enemy);
        return guilds.FirstOrDefault(guild => guild.Id == camps.EnemyLeaderGuildId) ?? guilds.FirstOrDefault();
    }
}