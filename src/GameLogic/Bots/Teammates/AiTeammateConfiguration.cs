// <copyright file="AiTeammateConfiguration.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots.Teammates;

/// <summary>
/// The configuration of the <see cref="AiTeammatePlugIn"/>.
/// </summary>
public class AiTeammateConfiguration
{
    /// <summary>
    /// The default of the <see cref="BrainAddress"/>. The example brain listens there.
    /// </summary>
    internal const string DefaultBrainAddress = "http://127.0.0.1:5077/mcp";

    /// <summary>
    /// Gets or sets the address of the brain.
    /// </summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.AiTeammateConfiguration_BrainAddress_Name), Description = nameof(PlugInResources.AiTeammateConfiguration_BrainAddress_Description))]
    public string BrainAddress { get; set; } = DefaultBrainAddress;

    /// <summary>
    /// Gets or sets the longest time to wait for an answer of the brain.
    /// </summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.AiTeammateConfiguration_AnswerTimeout_Name), Description = nameof(PlugInResources.AiTeammateConfiguration_AnswerTimeout_Description))]
    public TimeSpan AnswerTimeout { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Gets or sets the shortest time between two remarks which nobody asked for.
    /// </summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.AiTeammateConfiguration_RemarkInterval_Name), Description = nameof(PlugInResources.AiTeammateConfiguration_RemarkInterval_Description))]
    public TimeSpan RemarkInterval { get; set; } = TimeSpan.FromMinutes(3);

    /// <summary>
    /// Gets or sets the time after which the teammate starts a conversation, if nobody said anything.
    /// </summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.AiTeammateConfiguration_QuietTime_Name), Description = nameof(PlugInResources.AiTeammateConfiguration_QuietTime_Description))]
    public TimeSpan QuietTime { get; set; } = TimeSpan.FromMinutes(10);

    /// <summary>
    /// Gets or sets the number of the latest lines which the brain gets with each occasion.
    /// </summary>
    [Range(1, 200)]
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.AiTeammateConfiguration_RecentLines_Name), Description = nameof(PlugInResources.AiTeammateConfiguration_RecentLines_Description))]
    public int RecentLines { get; set; } = 20;

    /// <summary>
    /// Gets or sets the highest number of older lines about the same topic which the brain gets with each occasion.
    /// </summary>
    [Range(0, 200)]
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.AiTeammateConfiguration_RelatedLines_Name), Description = nameof(PlugInResources.AiTeammateConfiguration_RelatedLines_Description))]
    public int RelatedLines { get; set; } = 8;

    /// <summary>
    /// Gets or sets the highest number of notes which the brain gets with each occasion.
    /// </summary>
    [Range(0, 1000)]
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.AiTeammateConfiguration_Notes_Name), Description = nameof(PlugInResources.AiTeammateConfiguration_Notes_Description))]
    public int Notes { get; set; } = 60;

    /// <summary>
    /// Gets or sets the personality of the teammate, in your own words. If it's empty, it follows from its name.
    /// </summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.AiTeammateConfiguration_Personality_Name), Description = nameof(PlugInResources.AiTeammateConfiguration_Personality_Description))]
    public string Personality { get; set; } = string.Empty;
}
