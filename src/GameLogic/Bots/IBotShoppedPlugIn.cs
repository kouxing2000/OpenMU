// <copyright file="IBotShoppedPlugIn.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

using System.Runtime.InteropServices;
using MUnique.OpenMU.PlugIns;

/// <summary>
/// Plugins which are called when a server-side bot bought something from the merchants
/// (see <see cref="BotOutfitter"/>).
/// </summary>
[Guid("5D0C7A3E-2B61-4F0B-9C27-83E6A1D4F59B")]
[PlugInPoint("Bot shopped", "Plugins which are called when a server-side bot bought something from the merchants.")]
public interface IBotShoppedPlugIn
{
    /// <summary>
    /// Is called when the bot finished its shopping.
    /// </summary>
    /// <param name="bot">The bot.</param>
    /// <param name="items">The bought items.</param>
    void BotShopped(Player bot, IReadOnlyCollection<Item> items);
}
