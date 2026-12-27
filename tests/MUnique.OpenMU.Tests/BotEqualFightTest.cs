// <copyright file="BotEqualFightTest.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Tests;

using MUnique.OpenMU.GameLogic;
using MUnique.OpenMU.GameLogic.Attributes;
using MUnique.OpenMU.GameLogic.Bots;
using MUnique.OpenMU.GameLogic.Offline;
using MUnique.OpenMU.Interfaces;

/// <summary>
/// Tests that both sides are equal in number when a player fights against the bots of a rival guild (see
/// <see cref="BotConfiguration.EqualFights"/>).
/// </summary>
[TestFixture]
internal class BotEqualFightTest
{
    private const uint OwnGuild = 1001;
    private const uint RivalGuild = 1002;

    private static readonly DateTime Start = DateTime.UtcNow;

    /// <summary>
    /// Tests that nobody helps the opponent of a player who is alone.
    /// </summary>
    [Test]
    public async ValueTask SinglePlayerFightsAgainstOneAsync()
    {
        var (_, _, player, rivals) = await CreateAsync(0, 4).ConfigureAwait(false);
        await JoinPartyAsync(rivals[0], rivals[1]).ConfigureAwait(false);

        await HitAsync(rivals[0], player).ConfigureAwait(false);

        AssertFighters(rivals, rivals[0]);
    }

    /// <summary>
    /// Tests that only as many fight back as there are players on the other side, even if an area skill hits more of them.
    /// </summary>
    /// <param name="teamSize">The number of bots in the party of the player.</param>
    [TestCase(0)]
    [TestCase(2)]
    public async ValueTask AreaSkillDoesNotAlarmMoreAsync(int teamSize)
    {
        var (_, team, player, rivals) = await CreateAsync(teamSize, 6).ConfigureAwait(false);
        await JoinPartyAsync([player, .. team]).ConfigureAwait(false);

        foreach (var rival in rivals)
        {
            await HitAsync(rival, player).ConfigureAwait(false);
        }

        Assert.That(rivals.Count(IsFighting), Is.EqualTo(teamSize + 1));
    }

    /// <summary>
    /// Tests that the attacked bot is helped by its own party first, and that the fighters attack different members of
    /// the party of the player.
    /// </summary>
    [Test]
    public async ValueTask PartyFightsAgainstPartyAsync()
    {
        var (_, team, player, rivals) = await CreateAsync(2, 6).ConfigureAwait(false);
        await JoinPartyAsync([player, .. team]).ConfigureAwait(false);
        await JoinPartyAsync(rivals[3], rivals[4], rivals[5]).ConfigureAwait(false);

        await HitAsync(rivals[4], player).ConfigureAwait(false);

        AssertFighters(rivals, rivals[3], rivals[4], rivals[5]);
        Assert.That(rivals.Skip(3).Select(rival => rival.RecentAggressor), Is.EquivalentTo(team.Append(player)));
        Assert.That(team, Has.All.Matches<OfflinePlayer>(bot => ReferenceEquals(CombatHandler.FindOpponent(bot, 8), rivals[4])));
    }

    /// <summary>
    /// Tests that others fill up the number when the party of the attacked bot is too small.
    /// </summary>
    [Test]
    public async ValueTask OthersHelpAsync()
    {
        var (_, team, player, rivals) = await CreateAsync(2, 5).ConfigureAwait(false);
        await JoinPartyAsync([player, .. team]).ConfigureAwait(false);
        await JoinPartyAsync(rivals[0], rivals[1]).ConfigureAwait(false);

        await HitAsync(rivals[0], player).ConfigureAwait(false);

        Assert.That(rivals.Take(2), Has.All.Matches<OfflinePlayer>(IsFighting));
        Assert.That(rivals.Count(IsFighting), Is.EqualTo(3));
    }

    /// <summary>
    /// Tests that the bots in the party of the player don't start fights with others when they hit them by accident.
    /// </summary>
    [Test]
    public async ValueTask TeamDoesNotAlarmMoreAsync()
    {
        var (_, team, player, rivals) = await CreateAsync(1, 3).ConfigureAwait(false);
        await JoinPartyAsync(player, team[0]).ConfigureAwait(false);

        await HitAsync(rivals[2], team[0]).ConfigureAwait(false);

        AssertFighters(rivals);
    }

    /// <summary>
    /// Tests that the player can attack another one after an opponent died.
    /// </summary>
    [Test]
    public async ValueTask NextOneFightsAfterDeathAsync()
    {
        var (_, _, player, rivals) = await CreateAsync(0, 2).ConfigureAwait(false);
        await HitAsync(rivals[0], player).ConfigureAwait(false);
        await HitAsync(rivals[1], player).ConfigureAwait(false);
        AssertFighters(rivals, rivals[0]);

        rivals[0].IsAlive = false;
        await HitAsync(rivals[1], player).ConfigureAwait(false);

        AssertFighters(rivals, rivals[1]);
    }

    /// <summary>
    /// Tests that all attacked bots fight back when the option is off.
    /// </summary>
    [Test]
    public async ValueTask AllFightBackByDefaultAsync()
    {
        var (environment, _, player, rivals) = await CreateAsync(0, 3).ConfigureAwait(false);
        BotFeaturePlugIn.GetConfiguration(environment.Context)!.EqualFights = false;

        await HitAsync(rivals[0], player).ConfigureAwait(false);
        await HitAsync(rivals[1], player).ConfigureAwait(false);

        AssertFighters(rivals, rivals[0], rivals[1]);
    }

    /// <summary>
    /// Tests that the bots around a player form parties of the same size as the party of the player, only with
    /// those of the same side, and that they separate as soon as the player is alone.
    /// </summary>
    [Test]
    public async ValueTask PartiesAreLikeThePartyOfThePlayerAsync()
    {
        var (environment, team, player, rivals) = await CreateAsync(6, 7).ConfigureAwait(false);
        var others = team.Skip(2).ToList();
        await JoinPartyAsync(player, team[0], team[1]).ConfigureAwait(false);
        await JoinPartyAsync(rivals[0], rivals[1]).ConfigureAwait(false);
        await JoinPartyAsync(rivals[2], others[0], others[1]).ConfigureAwait(false);
        var elsewhere = await environment.AddBotsAsync(2, 200, 200).ConfigureAwait(false);
        foreach (var bot in elsewhere)
        {
            await environment.MoveToMapAsync(bot, await environment.GetMapAsync(1).ConfigureAwait(false)).ConfigureAwait(false);
        }

        await JoinPartyAsync(elsewhere[0], elsewhere[1]).ConfigureAwait(false);
        var matcher = new BotPartyMatcher(environment.Context);

        await matcher.UpdateAsync(Start).ConfigureAwait(false);

        Assert.That(GetPartySizes(rivals), Is.EqualTo(new[] { 1, 3, 3 }));
        Assert.That(GetPartySizes(others), Is.EqualTo(new[] { 1, 3 }));
        Assert.That(rivals.Select(rival => rival.Party).OfType<Party>().Intersect(others.Select(bot => bot.Party)), Is.Empty);
        Assert.That(player.Party!.PartyList, Is.EquivalentTo(new Player[] { player, team[0], team[1] }));

        // As long as nothing changes, the parties stay as they are.
        var parties = rivals.Select(rival => rival.Party).ToList();
        await matcher.UpdateAsync(Start.AddSeconds(10)).ConfigureAwait(false);
        Assert.That(rivals.Select(rival => rival.Party), Is.EqualTo(parties));

        await player.Party.KickMySelfAsync(player).ConfigureAwait(false);
        await matcher.UpdateAsync(Start.AddSeconds(20)).ConfigureAwait(false);

        Assert.That(rivals.Concat(team).Select(bot => bot.Party), Is.All.Null);
        Assert.That(elsewhere.Select(bot => bot.Party), Is.All.Not.Null);
    }

    /// <summary>
    /// Creates a player, bots of the same guild, and bots of a rival guild. All stand next to each other.
    /// </summary>
    private static async ValueTask<(BotGuildTestEnvironment Environment, List<OfflinePlayer> Team, Player Player, List<OfflinePlayer> Rivals)> CreateAsync(int teamSize, int rivalCount)
    {
        var environment = BotGuildTestEnvironment.Create(null, typeof(BotFeaturePlugIn));
        environment.Context.FeaturePlugIns.GetPlugIn<BotFeaturePlugIn>()!.Configuration = new BotConfiguration { EqualFights = true };
        var team = await environment.AddBotsAsync(teamSize, 200, 200).ConfigureAwait(false);
        var rivals = new List<OfflinePlayer>();
        for (var i = 0; i < rivalCount; i++)
        {
            rivals.Add(await environment.AddBotAsync($"Rival{i}", 200).ConfigureAwait(false));
        }

        var player = await environment.AddHumanAsync("Hero").ConfigureAwait(false);
        foreach (var member in team.Append(player))
        {
            member.GuildStatus = new GuildMemberStatus(OwnGuild, GuildPosition.NormalMember);
        }

        foreach (var rival in rivals)
        {
            rival.GuildStatus = new GuildMemberStatus(RivalGuild, GuildPosition.NormalMember);
        }

        environment.Context.UpdateGuildHostility(OwnGuild, [OwnGuild], RivalGuild, [RivalGuild], true);
        return (environment, team, player, rivals);
    }

    private static async ValueTask JoinPartyAsync(params Player[] members)
    {
        if (members.Length < 2)
        {
            return;
        }

        var party = members[0].GameContext.PartyManager.CreateParty();
        foreach (var member in members)
        {
            await party.AddAsync(member).ConfigureAwait(false);
        }
    }

    private static ValueTask HitAsync(Player defender, Player attacker)
        => new BotSelfDefensePlugIn().AttackableGotHitAsync(defender, attacker, new HitInfo(10, 0, DamageAttributes.Undefined));

    private static bool IsFighting(OfflinePlayer bot) => CombatHandler.FindOpponent(bot, 8) is not null;

    private static void AssertFighters(IEnumerable<OfflinePlayer> rivals, params OfflinePlayer[] expected)
        => Assert.That(rivals.Where(IsFighting).Select(rival => rival.Name), Is.EquivalentTo(expected.Select(rival => rival.Name)));

    /// <summary>
    /// Gets the sizes of the parties to which the bots belong. Those without a party count as a single one with the size 1.
    /// </summary>
    private static IEnumerable<int> GetPartySizes(IEnumerable<OfflinePlayer> bots)
        => bots.GroupBy(bot => bot.Party).Select(party => party.Count()).Order().ToList();
}
