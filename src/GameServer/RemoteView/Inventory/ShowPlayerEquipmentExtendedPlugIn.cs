// <copyright file="ShowPlayerEquipmentExtendedPlugIn.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameServer.RemoteView.Inventory;

using System.Runtime.InteropServices;
using MUnique.OpenMU.GameLogic;
using MUnique.OpenMU.GameLogic.Attributes;
using MUnique.OpenMU.GameLogic.Views.Inventory;
using MUnique.OpenMU.Network;
using MUnique.OpenMU.Network.Packets.ServerToClient;
using MUnique.OpenMU.Network.PlugIns;
using MUnique.OpenMU.PlugIns;

/// <summary>
/// The implementation of the <see cref="IShowPlayerEquipmentPlugIn"/> which sends the equipped items to the open source client.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.ShowPlayerEquipmentExtendedPlugIn_Name), Description = nameof(PlugInResources.ShowPlayerEquipmentExtendedPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("6B0E9D34-52C7-4F1A-A8D3-19E4C7F25B80")]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
public class ShowPlayerEquipmentExtendedPlugIn : IShowPlayerEquipmentPlugIn
{
    private readonly RemotePlayer _player;

    /// <summary>
    /// Initializes a new instance of the <see cref="ShowPlayerEquipmentExtendedPlugIn"/> class.
    /// </summary>
    /// <param name="player">The player.</param>
    public ShowPlayerEquipmentExtendedPlugIn(RemotePlayer player) => this._player = player;

    /// <inheritdoc/>
    public async ValueTask ShowPlayerEquipmentAsync(Player otherPlayer)
    {
        var connection = this._player.Connection;
        if (connection is null || otherPlayer.Inventory is not { } inventory)
        {
            return;
        }

        var items = inventory.EquippedItems.Where(item => item.Definition is not null).ToList();
        int Write()
        {
            var itemSerializer = this._player.ItemSerializer;
            var size = PlayerEquipmentExtendedRef.GetRequiredSize(items.Count, StoredItemRef.GetRequiredSize(itemSerializer.NeededSpace));
            var span = connection.Output.GetSpan(size)[..size];
            _ = new PlayerEquipmentExtendedRef(span)
            {
                CharacterName = otherPlayer.Name,
                Level = (ushort)(otherPlayer.Attributes?[Stats.TotalLevel] ?? 0),
                ItemCount = (byte)items.Count,
            };

            var actualSize = PlayerEquipmentExtendedRef.GetRequiredSize(0, 0);
            foreach (var item in items)
            {
                var storedItem = new StoredItemRef(span[actualSize..]);
                storedItem.ItemSlot = item.ItemSlot;
                actualSize += StoredItemRef.GetRequiredSize(itemSerializer.SerializeItem(storedItem.ItemData, item));
            }

            span[..actualSize].SetPacketSize();
            return actualSize;
        }

        await connection.SendAsync(Write).ConfigureAwait(false);
    }
}
