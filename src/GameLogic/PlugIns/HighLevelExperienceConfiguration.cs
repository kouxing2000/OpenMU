// <copyright file="HighLevelExperienceConfiguration.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.PlugIns;

/// <summary>
/// Configuration of the <see cref="HighLevelExperiencePlugIn"/>.
/// </summary>
public class HighLevelExperienceConfiguration
{
    /// <summary>
    /// Gets or sets the share (in percent) of the extra experience above level 255 which the characters still have to
    /// earn. 100 is the original game, 0 removes the extra experience.
    /// </summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.HighLevelExperienceConfiguration_ExtraExperiencePercent_Name), Description = nameof(PlugInResources.HighLevelExperienceConfiguration_ExtraExperiencePercent_Description))]
    [Range(0, 100)]
    public int ExtraExperiencePercent { get; set; } = 100;
}
