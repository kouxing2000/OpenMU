// <copyright file="BotTeamFightTest.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Tests;

using System.Threading;
using Moq;
using MUnique.OpenMU.DataModel.Configuration;
using MUnique.OpenMU.GameLogic;
using MUnique.OpenMU.GameLogic.Attributes;
using MUnique.OpenMU.GameLogic.Bots;
using MUnique.OpenMU.GameLogic.NPC;
using MUnique.OpenMU.GameLogic.Offline;
using MUnique.OpenMU.GameLogic.PlugIns;
using MUnique.OpenMU.Interfaces;
using MUnique.OpenMU.Pathfinding;
using BasicModel = MUnique.OpenMU.Persistence.BasicModel;

/// <summary>
/// Tests how the bots in the party of a player fight, against monsters and against other players.
/// </summary>
[TestFixture]
internal class BotTeamFightTest
{
    /// <summary>
    /// The number of the test monster. <see cref="CombatHandler"/> caches the combat stats of a monster by its
    /// number, so it must not be shared with other tests.
    /// </summary>
    private const short StrongMonsterNumber = 30017;

    /// <summary>
    /// Tests that a member of the team fights a monster near the player which it would avoid on its own.
    /// </summary>
    /// <param name="isTeamMember">Whether the bot is a member of the team.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async ValueTask TeamFightsStrongMonstersAsync(bool isTeamMember)
    {
        var (environment, bots, player, _) = await CreateAsync(1).ConfigureAwait(false);
        var bot = bots[0];
        bot.IsTeamMember = isTeamMember;
        bot.HuntingOrigin = player.Position;
        await AddStrongMonsterAsync(environment, new Point((byte)(player.Position.X + 7), player.Position.Y)).ConfigureAwait(false);
        var handler = CreateCombatHandler(bot);

        Assert.That(handler.HasTargetInHuntingRange(), Is.EqualTo(isTeamMember));
    }

    /// <summary>
    /// Tests that a member of the team engages the next monster at once in the middle of a fight, but needs
    /// some time to react to the first one.
    /// </summary>
    /// <param name="isInFight">Whether the bot just attacked something.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async ValueTask TeamDoesNotHesitateInAFightAsync(bool isInFight)
    {
        var (environment, bots, player, _) = await CreateAsync(1).ConfigureAwait(false);
        var bot = bots[0];
        bot.IsTeamMember = true;
        bot.HuntingOrigin = player.Position;
        bot.LastAttackUtc = isInFight ? DateTime.UtcNow : DateTime.UtcNow.AddMinutes(-1);
        await AddStrongMonsterAsync(environment, new Point((byte)(player.Position.X + 7), player.Position.Y)).ConfigureAwait(false);

        await CreateCombatHandler(bot).PerformAttackAsync().ConfigureAwait(false);

        Assert.That(bot.IsWalking, Is.EqualTo(isInFight));
    }

    /// <summary>
    /// Tests that the bots in the party of a player fight against a rival whom the player attacks, but not
    /// against others, and that the kills of those without a guild have no consequences.
    /// </summary>
    [Test]
    public async ValueTask TeamHelpsAgainstRivalAsync()
    {
        var (_, bots, player, rival) = await CreateAsync(3).ConfigureAwait(false);
        bots[1].GuildStatus = null;
        await JoinPartyAsync(player, bots[0], bots[1]).ConfigureAwait(false);
        Assert.That(BotPvpRules.IsLegalPvpTarget(bots[0], rival), Is.False);

        await HitAsync(rival, player).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(CombatHandler.FindOpponent(bots[0], 8), Is.SameAs(rival));
            Assert.That(CombatHandler.FindOpponent(bots[1], 8), Is.SameAs(rival), "It has no guild, but fights for the player.");
            Assert.That(CombatHandler.FindOpponent(bots[2], 8), Is.Null, "It's not in the party.");
            Assert.That(IsExempted(bots[1], rival), Is.True);
            Assert.That(IsExempted(rival, bots[1]), Is.True);
        });

        await player.Party!.KickMySelfAsync(bots[1]).ConfigureAwait(false);
        Assert.That(IsExempted(bots[1], rival), Is.False);

        static bool IsExempted(Player attacker, Player defender)
        {
            var eventArgs = new PlayerKillPenaltyExemptionArgs();
            new BotSelfDefensePlugIn().CheckExemption(attacker, defender, eventArgs);
            return eventArgs.IsExempted;
        }
    }

    /// <summary>
    /// Tests that the bots help when a rival attacks the player or another bot of the party.
    /// </summary>
    /// <param name="isPlayerAttacked">Whether the player is attacked, instead of the other bot.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async ValueTask TeamDefendsItsMembersAsync(bool isPlayerAttacked)
    {
        var (_, bots, player, rival) = await CreateAsync(2).ConfigureAwait(false);
        await JoinPartyAsync(player, bots[0], bots[1]).ConfigureAwait(false);

        await HitAsync(isPlayerAttacked ? player : bots[1], rival).ConfigureAwait(false);

        Assert.That(CombatHandler.FindOpponent(bots[0], 8), Is.SameAs(rival));
    }

    /// <summary>
    /// Tests that the bots don't get into a fight with somebody who belongs to no rival guild, because a
    /// kill would make them outlaws.
    /// </summary>
    [Test]
    public async ValueTask TeamStaysOutOfOtherFightsAsync()
    {
        var (_, bots, player, stranger) = await CreateAsync(1).ConfigureAwait(false);
        stranger.GuildStatus = null;
        await JoinPartyAsync(player, bots[0]).ConfigureAwait(false);

        await HitAsync(stranger, player).ConfigureAwait(false);
        await HitAsync(player, stranger).ConfigureAwait(false);

        Assert.That(CombatHandler.FindOpponent(bots[0], 8), Is.Null);
    }

    /// <summary>
    /// Tests that the bots of a party without a player keep out of the fights of each other.
    /// </summary>
    [Test]
    public async ValueTask PartyOfBotsDoesNotHelpAsync()
    {
        var (_, bots, _, rival) = await CreateAsync(2).ConfigureAwait(false);
        await JoinPartyAsync(bots[0], bots[1]).ConfigureAwait(false);

        await HitAsync(bots[1], rival).ConfigureAwait(false);

        Assert.That(CombatHandler.FindOpponent(bots[0], 8), Is.Null);
    }

    /// <summary>
    /// Tests that a member of the team goes for the opponent of the player, instead of walking back into its
    /// formation because there are no monsters around.
    /// </summary>
    [Test]
    public async ValueTask TeamStaysInTheFightAsync()
    {
        var (environment, bots, player, rival) = await CreateAsync(1).ConfigureAwait(false);
        var bot = bots[0];
        await JoinPartyAsync(player, bot).ConfigureAwait(false);
        bot.IsTeamMember = true;
        bot.LastAttackUtc = DateTime.UtcNow;
        await bot.MoveAsync(new Point((byte)(player.Position.X - 7), player.Position.Y)).ConfigureAwait(false);
        await rival.MoveAsync(new Point((byte)(player.Position.X + 6), player.Position.Y)).ConfigureAwait(false);
        await HitAsync(rival, player).ConfigureAwait(false);
        await using var navigator = new BotNavigator(bot);

        await navigator.TryFollowTeamLeaderAsync(environment.Map, false, false, CancellationToken.None).ConfigureAwait(false);
        Assert.That(bot.IsWalking, Is.False);

        await CreateCombatHandler(bot).PerformAttackAsync().ConfigureAwait(false);
        Assert.That(bot.IsWalking, Is.True);
        Assert.That(bot.WalkTarget.X, Is.GreaterThan(player.Position.X));
    }

    /// <summary>
    /// Tests that a bot of the team stays where it is as long as it's three to five tiles away from the player, and
    /// makes room some time after the player came closer.
    /// </summary>
    /// <param name="distance">The distance to the player.</param>
    /// <param name="isMoving">Whether the bot should go to its place.</param>
    [TestCase(0, true)]
    [TestCase(2, true)]
    [TestCase(3, false)]
    [TestCase(5, false)]
    [TestCase(6, true)]
    public async ValueTask TeamKeepsItsDistanceAsync(int distance, bool isMoving)
    {
        var (environment, bots, player, _) = await CreateAsync(1).ConfigureAwait(false);
        var bot = bots[0];
        await JoinPartyAsync(player, bot).ConfigureAwait(false);
        bot.IsTeamMember = true;
        await bot.MoveAsync(new Point(player.Position.X, (byte)(player.Position.Y + distance))).ConfigureAwait(false);
        var now = DateTimeOffset.UtcNow;
        var time = new Mock<TimeProvider>();
        time.Setup(provider => provider.GetUtcNow()).Returns(() => now);
        await using var navigator = new BotNavigator(bot, time.Object);

        await navigator.TryFollowTeamLeaderAsync(environment.Map, false, false, CancellationToken.None).ConfigureAwait(false);
        now += TimeSpan.FromMinutes(1);
        await navigator.TryFollowTeamLeaderAsync(environment.Map, false, false, CancellationToken.None).ConfigureAwait(false);

        Assert.That(bot.IsWalking, Is.EqualTo(isMoving));
        if (isMoving)
        {
            Assert.That(bot.WalkTarget.EuclideanDistanceTo(player.Position), Is.InRange(3, 5));
        }
    }

    /// <summary>
    /// Creates bots and a player who belong to the same guild, and another bot of a rival guild. All stand
    /// next to each other.
    /// </summary>
    private static async ValueTask<(BotGuildTestEnvironment Environment, List<OfflinePlayer> Bots, Player Player, Player Rival)> CreateAsync(int botCount)
    {
        const uint ownGuild = 1001;
        const uint rivalGuild = 1002;
        var environment = BotGuildTestEnvironment.Create();
        var bots = await environment.AddBotsAsync(botCount, 200, 200).ConfigureAwait(false);
        var rival = await environment.AddBotAsync("Rival", 200).ConfigureAwait(false);
        var player = await environment.AddHumanAsync("Hero").ConfigureAwait(false);
        foreach (var member in bots.Append(player))
        {
            member.GuildStatus = new GuildMemberStatus(ownGuild, GuildPosition.NormalMember);
        }

        rival.GuildStatus = new GuildMemberStatus(rivalGuild, GuildPosition.NormalMember);
        environment.Context.UpdateGuildHostility(ownGuild, [ownGuild], rivalGuild, [rivalGuild], true);
        return (environment, bots, player, rival);
    }

    private static async ValueTask JoinPartyAsync(params Player[] members)
    {
        var party = members[0].GameContext.PartyManager.CreateParty();
        foreach (var member in members)
        {
            await party.AddAsync(member).ConfigureAwait(false);
        }
    }

    private static ValueTask HitAsync(Player defender, Player attacker)
        => new BotSelfDefensePlugIn().AttackableGotHitAsync(defender, attacker, new HitInfo(10, 0, DamageAttributes.Undefined));

    private static CombatHandler CreateCombatHandler(OfflinePlayer bot)
    {
        var settings = new BotMuHelperSettings();
        return new CombatHandler(bot, settings, new MovementHandler(bot, settings));
    }

    private static async ValueTask AddStrongMonsterAsync(BotGuildTestEnvironment environment, Point position)
    {
        var definition = new BasicModel.MonsterDefinition { Id = Guid.NewGuid(), Number = StrongMonsterNumber, ObjectKind = NpcObjectKind.Monster };
        foreach (var (attribute, value) in new[] { (Stats.Level, 900f), (Stats.MaximumHealth, 1_000_000f), (Stats.MinimumPhysBaseDmg, 10_000f), (Stats.MaximumPhysBaseDmg, 10_000f) })
        {
            definition.Attributes.Add(new BasicModel.MonsterAttribute { AttributeDefinition = attribute, Value = value });
        }

        var spawnArea = new BasicModel.MonsterSpawnArea { MonsterDefinition = definition, GameMap = environment.Map.Definition, X1 = position.X, X2 = position.X, Y1 = position.Y, Y2 = position.Y, Quantity = 1 };
        var monster = new Monster(
            spawnArea,
            definition,
            environment.Map,
            NullDropGenerator.Instance,
            new Mock<INpcIntelligence>().Object,
            environment.Context.PlugInManager,
            environment.Context.PathFinderPool);
        monster.Initialize();
        await environment.Map.AddAsync(monster).ConfigureAwait(false);
    }
}
