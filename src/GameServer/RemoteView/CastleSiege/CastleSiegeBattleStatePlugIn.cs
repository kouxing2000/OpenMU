// <copyright file="CastleSiegeBattleStatePlugIn.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameServer.RemoteView.CastleSiege;

using System.Runtime.InteropServices;
using MUnique.OpenMU.GameLogic.Views.CastleSiege;
using MUnique.OpenMU.Network;
using MUnique.OpenMU.Network.Packets.ServerToClient;
using MUnique.OpenMU.PlugIns;

/// <summary>
/// The default implementation of the <see cref="ICastleSiegeBattleStatePlugIn"/>
/// which forwards the start and the end of the battle to the game client.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.CastleSiegeBattleStatePlugIn_Name), Description = nameof(PlugInResources.CastleSiegeBattleStatePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("CC17688D-E2C7-4F8D-B263-D72D6D536EA4")]
public class CastleSiegeBattleStatePlugIn : ICastleSiegeBattleStatePlugIn
{
    private readonly RemotePlayer _player;

    /// <summary>
    /// Initializes a new instance of the <see cref="CastleSiegeBattleStatePlugIn"/> class.
    /// </summary>
    /// <param name="player">The player.</param>
    public CastleSiegeBattleStatePlugIn(RemotePlayer player) => this._player = player;

    /// <inheritdoc />
    public async ValueTask ShowBattleStateAsync(bool isOngoing, TimeSpan remainingTime)
    {
        if (this._player.Connection is not { } connection)
        {
            return;
        }

        int WriteState()
        {
            var length = CastleSiegeBattleStartEndRef.Length;
            var span = connection.Output.GetSpan(length)[..length];

            // The packet just sets one bit, but the client evaluates the whole byte. The memory may contain older data.
            span.Clear();
            _ = new CastleSiegeBattleStartEndRef(span) { IsStarted = isOngoing };
            return length;
        }

        await connection.SendAsync(WriteState).ConfigureAwait(false);
        if (isOngoing)
        {
            // The client counts down on its own from here.
            var minutes = (int)Math.Clamp(Math.Ceiling(remainingTime.TotalMinutes), 0, byte.MaxValue * 60);
            await connection.SendCastleSiegeRemainingTimeAsync((byte)(minutes / 60), (byte)(minutes % 60)).ConfigureAwait(false);
        }
    }
}
