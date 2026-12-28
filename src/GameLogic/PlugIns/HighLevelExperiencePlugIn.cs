// <copyright file="HighLevelExperiencePlugIn.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using MUnique.OpenMU.GameLogic.Attributes;
using MUnique.OpenMU.PlugIns;

/// <summary>
/// Shortens the way from level 255 to the maximum level. The original game adds a steeply growing extra to the experience
/// of these levels. This plugin gives the characters more experience instead of changing the experience table, because the
/// game client computes the table on its own, and the characters keep their level and experience this way.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HighLevelExperiencePlugIn_Name), Description = nameof(PlugInResources.HighLevelExperiencePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("4E67E31E-8CA7-4376-8F3E-D113F09E6FAC")]
public class HighLevelExperiencePlugIn : IExperienceCalculationPlugIn, ISupportCustomConfiguration<HighLevelExperienceConfiguration>, ISupportDefaultCustomConfiguration
{
    /// <inheritdoc />
    public HighLevelExperienceConfiguration? Configuration { get; set; }

    /// <inheritdoc />
    public ValueTask CalculateExperienceAsync(Player player, ExperienceCalculationArgs args)
    {
        var percent = Math.Clamp((this.Configuration ??= new HighLevelExperienceConfiguration()).ExtraExperiencePercent, 0, 100);
        if (percent < 100 && !args.IsMasterExperience && player.Attributes is { } attributes)
        {
            args.Experience *= GetMultiplier(player.GameContext.ExperienceTable, (int)attributes[Stats.Level], percent);
        }

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new HighLevelExperienceConfiguration();

    /// <summary>
    /// Gets the factor by which the experience grows, so that the level takes as long as without the removed part of
    /// the extra experience.
    /// </summary>
    /// <param name="experienceTable">The experience which is required for each level.</param>
    /// <param name="level">The current level.</param>
    /// <param name="extraExperiencePercent">The share of the extra experience which remains.</param>
    /// <returns>The factor.</returns>
    internal static double GetMultiplier(long[] experienceTable, int level, int extraExperiencePercent)
    {
        if (level < 0 || level + 1 >= experienceTable.Length)
        {
            return 1;
        }

        var required = experienceTable[level + 1] - experienceTable[level];
        var removed = (GetExtraExperience(level + 1) - GetExtraExperience(level)) * (100 - extraExperiencePercent) / 100.0;

        // A server with its own, flatter experience formula doesn't have the extra experience.
        return removed < required ? required / (required - removed) : 1;
    }

    /// <summary>
    /// Gets the part of the required experience which the original game adds for the levels above 255.
    /// </summary>
    private static long GetExtraExperience(long level)
        => level < 256 ? 0 : 1000 * (level - 247) * (level - 256) * (level - 256);
}
