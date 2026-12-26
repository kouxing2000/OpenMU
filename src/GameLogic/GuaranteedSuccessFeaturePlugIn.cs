// <copyright file="GuaranteedSuccessFeaturePlugIn.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic;

using System.Runtime.InteropServices;
using MUnique.OpenMU.PlugIns;

/// <summary>
/// While it's active, everything which has a success rate succeeds: upgrading an item with a jewel,
/// each crafting of the chaos machine and of the other crafting NPCs, refining stones and eating fruits.
/// </summary>
/// <remarks>
/// The configured success rates stay as they are, so they apply again as soon as the plugin is deactivated.
/// The price of a crafting is still based on them. The plugin is deactivated by default, because it takes
/// the risk out of every upgrade.
/// </remarks>
[PlugIn]
[Display(Name = nameof(PlugInResources.GuaranteedSuccessFeaturePlugIn_Name), Description = nameof(PlugInResources.GuaranteedSuccessFeaturePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("5B0F0B57-6C0B-4C55-9F0C-2C1D3B7E8A41")]
public class GuaranteedSuccessFeaturePlugIn : IFeaturePlugIn, IDisabledByDefault
{
    /// <summary>
    /// Determines whether upgrades and craftings of the player always succeed.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <returns><c>true</c>, if they always succeed; <c>false</c>, if their success rates apply.</returns>
    public static bool IsActive(Player player) => player.GameContext.FeaturePlugIns.GetPlugIn<GuaranteedSuccessFeaturePlugIn>() is not null;
}
