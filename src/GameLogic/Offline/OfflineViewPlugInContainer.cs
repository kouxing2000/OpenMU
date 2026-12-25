// <copyright file="OfflineViewPlugInContainer.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Offline;

using MUnique.OpenMU.GameLogic.Views;
using MUnique.OpenMU.GameLogic.Views.World;
using MUnique.OpenMU.PlugIns;

/// <summary>
/// A plugin container for the <see cref="OfflinePlayer"/>, providing stub implementations
/// of client-facing views necessary for successful safe-zone respawns, and - for the server-side
/// bots - of the views which ask a guild master for an answer.
/// </summary>
internal sealed class OfflineViewPlugInContainer : ICustomPlugInContainer<IViewPlugIn>
{
    private readonly IRespawnAfterDeathPlugIn _respawnPlugIn = new OfflineRespawnPlugIn();
    private readonly IMapChangePlugIn _mapChangePlugIn;
    private readonly OfflinePlayer _player;
    private readonly Bots.BotGuildRequestView _guildRequestView;

    /// <summary>
    /// Initializes a new instance of the <see cref="OfflineViewPlugInContainer"/> class.
    /// </summary>
    /// <param name="player">The offline player.</param>
    public OfflineViewPlugInContainer(OfflinePlayer player)
    {
        this._player = player;
        this._mapChangePlugIn = new OfflineMapChangePlugIn(player);
        this._guildRequestView = new Bots.BotGuildRequestView(player);
    }

    /// <inheritdoc/>
    public T? GetPlugIn<T>()
        where T : class, IViewPlugIn
    {
        if (typeof(T) == typeof(IRespawnAfterDeathPlugIn))
        {
            return (T)this._respawnPlugIn;
        }

        if (typeof(T) == typeof(IMapChangePlugIn))
        {
            return (T)this._mapChangePlugIn;
        }

        // Only the bots answer on their own - the guild of an offline leveling player is none of its business.
        if (this._player.Account?.IsBot == true)
        {
            return this._guildRequestView as T;
        }

        return null;
    }
}
