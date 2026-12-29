// <copyright file="BotSkillChoiceTest.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Tests;

using Moq;
using MUnique.OpenMU.DataModel.Configuration;
using MUnique.OpenMU.GameLogic;
using MUnique.OpenMU.GameLogic.Attributes;
using MUnique.OpenMU.GameLogic.Bots;
using MUnique.OpenMU.GameLogic.NPC;
using MUnique.OpenMU.GameLogic.Offline;
using MUnique.OpenMU.Pathfinding;
using MUnique.OpenMU.Tests.QuestScenarios;
using BasicModel = MUnique.OpenMU.Persistence.BasicModel;

/// <summary>
/// Tests how the bots choose between their skills during a fight.
/// </summary>
[TestFixture]
internal class BotSkillChoiceTest
{
    private const short TwistingSlashSkill = 41;

    private const short PhoenixShotSkill = 270;

    /// <summary>
    /// The number of the test monster. <see cref="CombatHandler"/> caches the combat stats of a monster by its
    /// number, so it must not be shared with other tests.
    /// </summary>
    private const short MonsterNumber = 30018;

    /// <summary>
    /// Tests that a bot which ran out of ability points saves them for a while, instead of casting its strong
    /// skill whenever the points suffice for a single cast. Otherwise it would change its skill every few seconds.
    /// </summary>
    [Test]
    public async ValueTask BotSavesAbilityForItsStrongSkillAsync()
    {
        await using var scenario = await QuestScenario.CreateAsync(BotClassNumbers.DarkKnightNumber, 60).ConfigureAwait(false);
        var knight = await CreateKnightAmongMonstersAsync(scenario).ConfigureAwait(false);
        var settings = new BotMuHelperSettings();
        var handler = new CombatHandler(knight, settings, new MovementHandler(knight, settings));

        Assert.That(await UsesAbilityAsync(1f).ConfigureAwait(false), Is.True, "It starts with its strong skill.");
        Assert.That(await UsesAbilityAsync(0.3f).ConfigureAwait(false), Is.True, "It uses the strong skill as long as it can.");
        Assert.That(await UsesAbilityAsync(0f).ConfigureAwait(false), Is.False, "It has no points left.");
        Assert.That(await UsesAbilityAsync(0.5f).ConfigureAwait(false), Is.False, "It saves the points, although they suffice for a cast.");
        Assert.That(await UsesAbilityAsync(0.8f).ConfigureAwait(false), Is.True, "It saved enough points.");
        Assert.That(await UsesAbilityAsync(0.3f).ConfigureAwait(false), Is.True, "It uses the strong skill until the points are used up again.");

        async ValueTask<bool> UsesAbilityAsync(float share)
        {
            var before = knight.Attributes![Stats.CurrentAbility] = knight.Attributes[Stats.MaximumAbility] * share;

            // The knight is made at random. Without energy, its mana wouldn't suffice for all the casts.
            knight.Attributes[Stats.CurrentMana] = knight.Attributes[Stats.MaximumMana];
            knight.LastAttackUtc = DateTime.UtcNow.AddMilliseconds(-2500);
            var lastAttack = knight.LastAttackUtc;
            await handler.PerformAttackAsync().ConfigureAwait(false);
            Assert.That(knight.LastAttackUtc, Is.GreaterThan(lastAttack), "It should attack in any case.");
            return knight.Attributes[Stats.CurrentAbility] < before;
        }
    }

    /// <summary>
    /// Tests that a bot doesn't attack again before a player could.
    /// </summary>
    [Test]
    public async ValueTask BotWaitsUntilItsLastAttackIsOverAsync()
    {
        await using var scenario = await QuestScenario.CreateAsync(BotClassNumbers.DarkKnightNumber, 60).ConfigureAwait(false);
        var knight = await CreateKnightAmongMonstersAsync(scenario).ConfigureAwait(false);
        var settings = new BotMuHelperSettings();
        var handler = new CombatHandler(knight, settings, new MovementHandler(knight, settings));
        knight.LastAttackUtc = DateTime.UtcNow.AddMilliseconds(-2500);
        var before = knight.LastAttackUtc;
        await handler.PerformAttackAsync().ConfigureAwait(false);
        var firstAttack = knight.LastAttackUtc;
        Assert.That(firstAttack, Is.GreaterThan(before));

        await handler.PerformAttackAsync().ConfigureAwait(false);
        Assert.That(knight.LastAttackUtc, Is.EqualTo(firstAttack), "The first attack is still going on.");

        knight.LastAttackUtc = DateTime.UtcNow.AddMilliseconds(-2500);
        var waitedSince = knight.LastAttackUtc;
        await handler.PerformAttackAsync().ConfigureAwait(false);
        Assert.That(knight.LastAttackUtc, Is.GreaterThan(waitedSince));
    }

    /// <summary>
    /// Tests that a bot uses another skill until it can use its strongest one again, like in the game client.
    /// </summary>
    [Test]
    public async ValueTask BotUsesOtherSkillDuringCooldownAsync()
    {
        await using var scenario = await QuestScenario.CreateAsync(BotClassNumbers.DarkKnightNumber, 60).ConfigureAwait(false);
        var fighter = await CreateBotAmongMonstersAsync(scenario, PhoenixShotSkill, bot => bot.Level, BotClassNumbers.RageFighterNumber, BotClassNumbers.FistMasterNumber).ConfigureAwait(false);
        var settings = new BotMuHelperSettings();
        var handler = new CombatHandler(fighter, settings, new MovementHandler(fighter, settings));
        var phoenixShotMana = scenario.Configuration.Skills.Single(skill => skill.Number == PhoenixShotSkill)
            .ConsumeRequirements.Single(requirement => requirement.Attribute == Stats.CurrentMana).MinimumValue;

        var usedMana = new List<float>();
        for (var i = 0; i < 4; i++)
        {
            var before = fighter.Attributes![Stats.CurrentMana] = fighter.Attributes[Stats.MaximumMana];
            fighter.Attributes[Stats.CurrentAbility] = fighter.Attributes[Stats.MaximumAbility];
            fighter.LastAttackUtc = DateTime.UtcNow.AddMilliseconds(-2500);
            var lastAttack = fighter.LastAttackUtc;
            await handler.PerformAttackAsync().ConfigureAwait(false);
            Assert.That(fighter.LastAttackUtc, Is.GreaterThan(lastAttack), "It should attack in any case.");
            usedMana.Add(before - fighter.Attributes[Stats.CurrentMana]);
        }

        TestContext.Out.WriteLine($"Phoenix Shot needs {phoenixShotMana} mana. Used: {string.Join(", ", usedMana)}");
        Assert.That(usedMana[0], Is.EqualTo(phoenixShotMana).Within(1), "It starts with its strong skill.");
        Assert.That(usedMana.Skip(1), Has.None.EqualTo(usedMana[0]));
    }

    /// <summary>
    /// Creates a knight of a player's team in front of five monsters, so that its area skill is the strongest one,
    /// although it's slow. The bots are made at random; the one with the most ability points can use it several times.
    /// </summary>
    private static ValueTask<BotPlayer> CreateKnightAmongMonstersAsync(QuestScenario scenario)
        => CreateBotAmongMonstersAsync(scenario, TwistingSlashSkill, bot => bot.Attributes![Stats.MaximumAbility], BotClassNumbers.DarkKnightNumber);

    private static async ValueTask<BotPlayer> CreateBotAmongMonstersAsync(QuestScenario scenario, short skillNumber, Func<BotPlayer, float> getSuitability, params byte[] classNumbers)
    {
        var generator = await BotCompanionTest.CreateGeneratorAsync(scenario).ConfigureAwait(false);
        var characters = await generator.EnsureCompanionsAsync(400).ConfigureAwait(false);
        var bots = await BotCompanionTest.SpawnAsync(scenario.GameContext, characters).ConfigureAwait(false);
        var skill = scenario.Configuration.Skills.Single(skill => skill.Number == skillNumber);
        var bot = bots
            .Where(bot => classNumbers.Contains(bot.SelectedCharacter!.CharacterClass!.Number)
                          && BotProgression.MeetsRequirements(skill, attribute => bot.Attributes![attribute]))
            .MaxBy(getSuitability)!;
        await bot.DrainPendingBotActionsAsync().ConfigureAwait(false);
        await bot.SkillList!.AddLearnedSkillAsync(skill).ConfigureAwait(false);

        var map = (await scenario.GameContext.GetMapAsync(0).ConfigureAwait(false))!;
        var position = Enumerable.Range(30, 200)
            .SelectMany(column => Enumerable.Range(30, 200).Select(row => new Point((byte)column, (byte)row)))
            .First(point => Enumerable.Range(-3, 7).All(dx => Enumerable.Range(-3, 7).All(dy =>
                map.Terrain.WalkMap[point.X + dx, point.Y + dy] && !map.Terrain.SafezoneMap[point.X + dx, point.Y + dy])));
        await bot.WarpToAsync(new ExitGate { Map = map.Definition, X1 = position.X, X2 = position.X, Y1 = position.Y, Y2 = position.Y }).ConfigureAwait(false);
        bot.HuntingOrigin = position;
        bot.IsTeamMember = true;
        foreach (var (x, y) in new[] { (1, -1), (1, 0), (1, 1), (2, 0), (2, 1) })
        {
            await AddMonsterAsync(scenario, map, new Point((byte)(position.X + x), (byte)(position.Y + y))).ConfigureAwait(false);
        }

        return bot;
    }

    private static async ValueTask AddMonsterAsync(QuestScenario scenario, GameMap map, Point position)
    {
        var definition = new BasicModel.MonsterDefinition { Id = Guid.NewGuid(), Number = MonsterNumber, ObjectKind = NpcObjectKind.Monster };
        foreach (var (attribute, value) in new[] { (Stats.Level, 10f), (Stats.MaximumHealth, 1_000_000f) })
        {
            definition.Attributes.Add(new BasicModel.MonsterAttribute { AttributeDefinition = attribute, Value = value });
        }

        var spawnArea = new BasicModel.MonsterSpawnArea { MonsterDefinition = definition, GameMap = map.Definition, X1 = position.X, X2 = position.X, Y1 = position.Y, Y2 = position.Y, Quantity = 1 };
        var monster = new Monster(
            spawnArea,
            definition,
            map,
            NullDropGenerator.Instance,
            new Mock<INpcIntelligence>().Object,
            scenario.GameContext.PlugInManager,
            scenario.GameContext.PathFinderPool);
        monster.Initialize();
        await map.AddAsync(monster).ConfigureAwait(false);
    }
}
