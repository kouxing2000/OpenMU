// <copyright file="BotFollowMode.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

using System.ComponentModel.DataAnnotations;
using MUnique.OpenMU.GameLogic.Properties;

/// <summary>
/// Defines which bots come to the map on which a player is, without being called.
/// </summary>
public enum BotFollowMode
{
    /// <summary>
    /// The bots go their own ways.
    /// </summary>
    [Display(Name = nameof(PlugInResources.BotFollowMode_Off), ResourceType = typeof(PlugInResources))]
    Off = 0,

    /// <summary>
    /// The bots which may enter the map and find monsters there which they can hunt safely.
    /// </summary>
    [Display(Name = nameof(PlugInResources.BotFollowMode_StrongEnough), ResourceType = typeof(PlugInResources))]
    StrongEnough = 1,

    /// <summary>
    /// All bots, regardless of their level, equipment and money.
    /// </summary>
    [Display(Name = nameof(PlugInResources.BotFollowMode_Everyone), ResourceType = typeof(PlugInResources))]
    Everyone = 2,
}
