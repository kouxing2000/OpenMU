// <copyright file="BotOutfitStyle.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

/// <summary>
/// How a bot chooses its armor.
/// </summary>
internal enum BotOutfitStyle
{
    /// <summary>
    /// The bot wears all parts of the same set.
    /// </summary>
    Set,

    /// <summary>
    /// The bot combines the parts of different sets as it likes.
    /// </summary>
    Mixed,

    /// <summary>
    /// The bot takes what is the best for its build, whatever it looks like.
    /// </summary>
    Practical,
}
