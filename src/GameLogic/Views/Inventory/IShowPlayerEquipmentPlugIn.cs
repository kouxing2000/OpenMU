// <copyright file="IShowPlayerEquipmentPlugIn.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Views.Inventory;

/// <summary>
/// Interface of a view whose implementation shows the equipped items of another player.
/// </summary>
public interface IShowPlayerEquipmentPlugIn : IViewPlugIn
{
    /// <summary>
    /// Shows the equipped items of the other player.
    /// </summary>
    /// <param name="otherPlayer">The other player.</param>
    ValueTask ShowPlayerEquipmentAsync(Player otherPlayer);
}
