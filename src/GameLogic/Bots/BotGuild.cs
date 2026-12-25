// <copyright file="BotGuild.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

/// <summary>
/// A guild whose master is a bot.
/// </summary>
/// <param name="Id">The runtime identifier of the guild at the guild server.</param>
/// <param name="Name">The name of the guild.</param>
/// <param name="Camp">The camp to which the guild belongs.</param>
/// <param name="MasterName">The name of the bot which leads the guild.</param>
/// <param name="MemberCount">The number of members, including the ones which are offline.</param>
internal sealed record BotGuild(uint Id, string Name, BotCamp Camp, string MasterName, int MemberCount);
