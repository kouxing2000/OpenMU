// <copyright file="PvpSwitchConfiguration.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;

/// <summary>
/// The configuration of the <see cref="PvpSwitchPlugIn"/>.
/// </summary>
public class PvpSwitchConfiguration
{
    /// <summary>
    /// Gets or sets a value indicating whether players and bots can damage each other in the open world.
    /// </summary>
    [Display(Name = nameof(PlugInResources.PvpSwitchConfiguration_IsPvpEnabled_Name), Description = nameof(PlugInResources.PvpSwitchConfiguration_IsPvpEnabled_Description), ResourceType = typeof(PlugInResources))]
    public bool IsPvpEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether the members of a party, a guild or an alliance can't damage
    /// each other in the open world, no matter if the fights are switched on.
    /// </summary>
    [Display(Name = nameof(PlugInResources.PvpSwitchConfiguration_ProtectsAllies_Name), Description = nameof(PlugInResources.PvpSwitchConfiguration_ProtectsAllies_Description), ResourceType = typeof(PlugInResources))]
    public bool ProtectsAllies { get; set; }
}
