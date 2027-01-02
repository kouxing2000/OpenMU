// <copyright file="BotSkillChoiceTest.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Tests;

using Moq;
using MUnique.OpenMU.DataModel;
using MUnique.OpenMU.DataModel.Configuration;
using MUnique.OpenMU.GameLogic;
using MUnique.OpenMU.GameLogic.Attributes;
using MUnique.OpenMU.GameLogic.Bots;
using MUnique.OpenMU.GameLogic.MiniGames;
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

    private const short FlameStrikeSkill = 236;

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
    /// Tests that a bot uses another skill until it can use its strongest one again, like in the game client. During an
    /// event, it doesn't try the other skills it likes today.
    /// </summary>
    [Test]
    public async ValueTask BotUsesOtherSkillDuringCooldownAsync()
    {
        await using var scenario = await QuestScenario.CreateAsync(BotClassNumbers.DarkKnightNumber, 60).ConfigureAwait(false);
        var fighter = await CreateBotAmongMonstersAsync(scenario, PhoenixShotSkill, bot => bot.Level, BotClassNumbers.RageFighterNumber, BotClassNumbers.FistMasterNumber).ConfigureAwait(false);
        await using var bloodCastle = CreateBloodCastle(scenario);
        fighter.CurrentMiniGame = bloodCastle;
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
        fighter.CurrentMiniGame = null;
    }

    /// <summary>
    /// Tests that a Magic Gladiator with a staff, who knows Flame Strike, casts one of its spells instead: the client
    /// of a player only offers that skill with a sword.
    /// </summary>
    [Test]
    public async ValueTask GladiatorWithStaffUsesNoSwordSkillAsync()
    {
        const byte staffGroup = 5;
        await using var scenario = await QuestScenario.CreateAsync(BotClassNumbers.DarkKnightNumber, 60).ConfigureAwait(false);
        var gladiator = await CreateBotAmongMonstersAsync(
            scenario,
            FlameStrikeSkill,
            bot => (HasStaff(bot) ? 1000 : 0) + bot.Level,
            BotClassNumbers.MagicGladiatorNumber,
            BotClassNumbers.DuelMasterNumber).ConfigureAwait(false);
        Assert.That(HasStaff(gladiator), Is.True);
        var flameStrike = scenario.Configuration.Skills.Single(skill => skill.Number == FlameStrikeSkill);
        var flameStrikeMana = flameStrike.ConsumeRequirements.Single(requirement => requirement.Attribute == Stats.CurrentMana).MinimumValue;
        var settings = new BotMuHelperSettings();
        var handler = new CombatHandler(gladiator, settings, new MovementHandler(gladiator, settings));
        for (var i = 0; i < 4; i++)
        {
            var before = gladiator.Attributes![Stats.CurrentMana] = gladiator.Attributes[Stats.MaximumMana];
            gladiator.Attributes[Stats.CurrentAbility] = gladiator.Attributes[Stats.MaximumAbility];
            gladiator.LastAttackUtc = DateTime.UtcNow.AddMilliseconds(-2500);
            var lastAttack = gladiator.LastAttackUtc;
            await handler.PerformAttackAsync().ConfigureAwait(false);
            Assert.That(gladiator.LastAttackUtc, Is.GreaterThan(lastAttack), "It should attack in any case.");
            Assert.That(before - gladiator.Attributes[Stats.CurrentMana], Is.Not.EqualTo(flameStrikeMana).Within(1));
        }

        Assert.That(BotProgression.HasWeaponForSkill(gladiator, flameStrike), Is.False);
        await gladiator.Inventory!.RemoveItemAsync(gladiator.Inventory.GetItem(InventoryConstants.LeftHandSlot) ?? gladiator.Inventory.GetItem(InventoryConstants.RightHandSlot)!).ConfigureAwait(false);
        var sword = scenario.Configuration.Items.First(item => item is { Group: 0, DropsFromMonsters: true });
        await gladiator.Inventory.AddItemAsync(InventoryConstants.LeftHandSlot, new TemporaryItem { Definition = sword, Durability = 10 }).ConfigureAwait(false);
        Assert.That(BotProgression.HasWeaponForSkill(gladiator, flameStrike), Is.True);

        static bool HasStaff(BotPlayer bot)
            => bot.Inventory!.EquippedItems.Any(item => item.Definition!.Group == staffGroup);
    }

    /// <summary>
    /// Tests that the area skill of a hunting bot only reaches the monsters which a player could hit with it, too.
    /// Twisting Slash hits what is next to the knight, and not what is next to its target. In an event it does, as
    /// teams of bots would be too weak otherwise.
    /// </summary>
    /// <param name="isInEvent">If set to <c>true</c>, the bot is in the Blood Castle.</param>
    [TestCase(false)]
    [TestCase(true)]
    public async ValueTask AreaSkillReachesNoFurtherThanThatOfPlayerAsync(bool isInEvent)
    {
        await using var scenario = await QuestScenario.CreateAsync(BotClassNumbers.DarkKnightNumber, 60).ConfigureAwait(false);
        var knight = await CreateKnightAmongMonstersAsync(scenario).ConfigureAwait(false);
        var map = knight.CurrentMap!;
        await AddMonsterAsync(scenario, map, new Point((byte)(knight.Position.X + 3), knight.Position.Y)).ConfigureAwait(false);
        await using var bloodCastle = CreateBloodCastle(scenario);
        knight.CurrentMiniGame = isInEvent ? bloodCastle : null;
        var settings = new BotMuHelperSettings();
        var handler = new CombatHandler(knight, settings, new MovementHandler(knight, settings));
        for (var i = 0; i < 20; i++)
        {
            knight.Attributes![Stats.CurrentAbility] = knight.Attributes[Stats.MaximumAbility];
            knight.Attributes[Stats.CurrentMana] = knight.Attributes[Stats.MaximumMana];
            knight.LastAttackUtc = DateTime.UtcNow.AddMilliseconds(-2500);
            await handler.PerformAttackAsync().ConfigureAwait(false);
        }

        var monsters = map.GetAttackablesInRange(knight.Position, 5).OfType<Monster>().ToList();
        Assert.That(monsters, Has.Count.EqualTo(6));
        foreach (var monster in monsters)
        {
            var wasHit = monster.Health < 1_000_000;
            Assert.That(wasHit, Is.EqualTo(isInEvent || monster.Position.X < knight.Position.X + 3), $"The monster is at {monster.Position}, the knight at {knight.Position}.");
        }

        knight.CurrentMiniGame = null;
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

    private static BloodCastleContext CreateBloodCastle(QuestScenario scenario)
    {
        var definition = new BasicModel.MiniGameDefinition
        {
            Type = MiniGameType.BloodCastle,
            EnterDuration = TimeSpan.FromMinutes(1),
            GameDuration = TimeSpan.FromMinutes(5),
            ExitDuration = TimeSpan.FromMinutes(1),
            Entrance = new BasicModel.ExitGate { Map = new BasicModel.GameMapDefinition { Number = 11 } },
        };
        var mapInitializer = new Mock<IMapInitializer>();
        mapInitializer.Setup(initializer => initializer.CreateGameMap(It.IsAny<GameMapDefinition>()))
            .Returns<GameMapDefinition>(map => new GameMap(map, TimeSpan.FromMinutes(1), 16));
        return new BloodCastleContext(new MiniGameMapKey(11, 1, string.Empty), definition, scenario.GameContext, mapInitializer.Object);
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
