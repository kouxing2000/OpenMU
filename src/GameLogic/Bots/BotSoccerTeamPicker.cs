// <copyright file="BotSoccerTeamPicker.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

using MUnique.OpenMU.GameLogic.Offline;

/// <summary>
/// Picks the two teams of a soccer match for a player: bots with a similar level, and among them the
/// ones which are close to the player.
/// </summary>
internal static class BotSoccerTeamPicker
{
    /// <summary>
    /// Bots whose level differs from the one of the player by the same number of these steps count as
    /// equally strong, so that the distance decides between them.
    /// </summary>
    private const int LevelStep = 30;

    /// <summary>
    /// Picks the teams. Both get the same number of players.
    /// </summary>
    /// <param name="host">The player who starts the match.</param>
    /// <param name="partyMembers">The other members of the player's party who can play. They always belong to the team of the player.</param>
    /// <param name="bots">The other bots which can play.</param>
    /// <param name="camps">The camps of the bot guilds, or <c>null</c> if there are none.</param>
    /// <param name="teamSize">The wanted number of players per team.</param>
    /// <returns>The team of the player and the team of the opponents. Both are empty when there are no opponents.</returns>
    public static (List<Player> RedTeam, List<Player> BlueTeam) Pick(Player host, IReadOnlyList<Player> partyMembers, IReadOnlyList<OfflinePlayer> bots, BotCamps? camps, int teamSize)
    {
        var ownCamp = camps?.GetCamp(host) ?? BotCamp.Ally;
        var ranked = bots
            .OrderBy(bot => Math.Abs(bot.Level - host.Level) / LevelStep)
            .ThenBy(bot => bot.GuildStatus is { } guildStatus && guildStatus.GuildId == host.GuildStatus?.GuildId ? 0 : 1)
            .ThenBy(bot => ReferenceEquals(bot.CurrentMap, host.CurrentMap) ? bot.GetDistanceTo(host.Position) : double.MaxValue)
            .ThenBy(bot => Math.Abs(bot.Level - host.Level))
            .ToList();
        var comrades = ranked.Where(bot => camps?.GetCamp(bot) == ownCamp).ToList();
        var enemies = ranked.Where(bot => camps?.GetCamp(bot) is { } camp && camp != ownCamp).ToList();

        // Bots without a camp fill up both teams, taking turns so that both get equally strong ones.
        var others = ranked.Except(comrades).Except(enemies).ToList();
        comrades.AddRange(others.Where((_, index) => index % 2 != 0));
        enemies.AddRange(others.Where((_, index) => index % 2 == 0));

        var humans = partyMembers.Where(member => member is not OfflinePlayer).ToList();
        var size = Math.Max(teamSize, humans.Count + 1);
        size = Math.Min(size, Math.Min(enemies.Count, 1 + partyMembers.Count + comrades.Count));
        if (size == 0)
        {
            return ([], []);
        }

        var redTeam = new List<Player> { host };
        redTeam.AddRange(humans.Concat(partyMembers.Except(humans)).Concat(comrades).Take(size - 1));
        return (redTeam, PreferOneGuild(enemies, size));
    }

    /// <summary>
    /// Takes the opponents from one guild, if it has enough of them: the client gives the members of one
    /// guild a cloak in the color of the team, so that they are easy to tell apart.
    /// </summary>
    private static List<Player> PreferOneGuild(List<OfflinePlayer> enemies, int size)
    {
        var guild = enemies
            .Where(bot => bot.GuildStatus is not null)
            .GroupBy(bot => bot.GuildStatus!.GuildId)
            .OrderByDescending(members => Math.Min(members.Count(), size))
            .ThenBy(members => members.Take(size).Sum(enemies.IndexOf))
            .FirstOrDefault()?
            .Take(size)
            .ToList() ?? [];
        return guild.Concat(enemies.Except(guild)).Take(size).ToList<Player>();
    }
}
