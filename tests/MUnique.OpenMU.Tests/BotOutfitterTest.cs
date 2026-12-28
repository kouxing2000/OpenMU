// <copyright file="BotOutfitterTest.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Tests;

using System.Threading;
using MUnique.OpenMU.DataModel;
using MUnique.OpenMU.DataModel.Configuration;
using MUnique.OpenMU.DataModel.Entities;
using MUnique.OpenMU.GameLogic;
using MUnique.OpenMU.GameLogic.Attributes;
using MUnique.OpenMU.GameLogic.Bots;
using MUnique.OpenMU.GameLogic.Offline;
using MUnique.OpenMU.Tests.QuestScenarios;

/// <summary>
/// Tests for the purchases of the bots, with the merchants of season 6.
/// </summary>
[TestFixture]
internal class BotOutfitterTest
{
    /// <summary>
    /// Tests that companions of all levels buy gear which they can wear, and then don't need anything anymore.
    /// </summary>
    [Test]
    public async ValueTask CompanionsGetFittingGearAsync()
    {
        await using var scenario = await QuestScenario.CreateAsync(BotClassNumbers.DarkKnightNumber, 1).ConfigureAwait(false);
        var bots = await CreateCompanionsAsync(scenario, 100).ConfigureAwait(false);
        foreach (var bot in bots)
        {
            await bot.DrainPendingBotActionsAsync().ConfigureAwait(false);
            var starterGear = GetGear(bot);
            await BotOutfitter.SupplyAsync(bot).ConfigureAwait(false);
            var gear = GetGear(bot);
            TestContext.Out.WriteLine($"{bot.Level} {bot.SelectedCharacter!.CharacterClass!.Name}: {string.Join(", ", gear.Select(item => $"{item.Definition!.Name} +{item.Level}"))}");

            Assert.That(BotOutfitter.FindNextMerchant(bot), Is.Null, bot.Name);
            Assert.That(gear, Has.Count.GreaterThanOrEqualTo(4));
            Assert.That(gear.Except(starterGear), Has.All.Matches<Item>(bot.CompliesRequirements));
            Assert.That(gear.Except(starterGear), Has.All.Matches<Item>(item => item.Definition!.DropsFromMonsters || item.Definition.IsAmmunition));
            Assert.That(bot.Inventory!.Items.Where(item => item.ItemSlot >= InventoryConstants.EquippableSlotsCount && item.Definition!.Group < 12), Is.Empty);
        }

        Assert.That(bots.SelectMany(GetGear).Count(item => item.Level >= 6), Is.GreaterThan(bots.Count * 2));
    }

    /// <summary>
    /// Tests that hardly two companions look the same: most of them wear one of many sets, others combine the parts,
    /// and they fight with different weapons.
    /// </summary>
    [Test]
    public async ValueTask CompanionsLookDifferentAsync()
    {
        await using var scenario = await QuestScenario.CreateAsync(BotClassNumbers.DarkKnightNumber, 1).ConfigureAwait(false);
        var outfits = new List<(BotOutfitStyle Style, string ClassName, List<Item> Armor, List<Item> Hands)>();
        foreach (var bot in await CreateCompanionsAsync(scenario, 400).ConfigureAwait(false))
        {
            await bot.DrainPendingBotActionsAsync().ConfigureAwait(false);
            await BotOutfitter.SupplyAsync(bot).ConfigureAwait(false);
            var gear = GetGear(bot);
            var armor = gear.Where(item => item.Definition!.Group > 6).ToList();
            var hands = gear.Where(item => item.Definition!.Group < 7 && !item.Definition.IsAmmunition).ToList();
            var style = BotStyle.GetOutfitStyle(bot.Name);
            TestContext.Out.WriteLine($"{style} {bot.Level} {bot.SelectedCharacter!.CharacterClass!.Name}: {string.Join(", ", hands.Concat(armor).Select(item => item.Definition!.Name))}");
            Assert.That(hands.Count(item => item.Definition!.Group < 6), Is.GreaterThan(0), bot.Name);
            if (bot.Level > 40)
            {
                outfits.Add((style, bot.SelectedCharacter.CharacterClass.Name, armor, hands));
            }
        }

        var fullSets = outfits.Where(outfit => outfit.Armor.Count >= 4 && outfit.Armor.Select(item => item.Definition!.Number).Distinct().Count() == 1).ToList();
        TestContext.Out.WriteLine($"{outfits.Count} companions, {fullSets.Count} full sets, {fullSets.Select(outfit => outfit.Armor[0].Definition).Distinct().Count()} different ones, {outfits.Select(outfit => outfit.Hands[0].Definition).Distinct().Count()} weapons");
        Assert.That(outfits.Where(outfit => outfit.Style == BotOutfitStyle.Set).Except(fullSets), Is.Empty);

        // The default merchants only sell the simple sets.
        Assert.That(fullSets.Select(outfit => outfit.Armor[0].Definition).Distinct().Count(), Is.GreaterThan(8));
        Assert.That(outfits.Select(outfit => outfit.Hands[0].Definition).Distinct().Count(), Is.GreaterThan(outfits.Count / 6));
    }

    /// <summary>
    /// Tests that a bot which isn't in the team of a player only buys what it can pay for.
    /// </summary>
    [Test]
    public async ValueTask OtherBotsPayAsync()
    {
        await using var scenario = await QuestScenario.CreateAsync(BotClassNumbers.DarkKnightNumber, 60).ConfigureAwait(false);
        var bots = await CreateCompanionsAsync(scenario, 60).ConfigureAwait(false);
        var buyers = 0;
        foreach (var bot in bots)
        {
            bot.Account!.LoginName = "bot0001";
            bot.Money = 50_000;
            Assert.That(await BotOutfitter.SupplyAsync(bot).ConfigureAwait(false), Is.Zero);
            Assert.That(bot.Money, Is.EqualTo(50_000));

            bot.Money = 500_000_000;
            var bought = await BotOutfitter.SupplyAsync(bot).ConfigureAwait(false);
            Assert.That(bot.Money, bought > 0 ? Is.LessThan(500_000_000) : Is.EqualTo(500_000_000));
            buyers += bought > 0 ? 1 : 0;
        }

        // What a bot can wear depends on its random class, level and build.
        Assert.That(buyers, Is.GreaterThan(bots.Count / 3));
    }

    /// <summary>
    /// Tests that a member of a team walks to a merchant when its leader is in town, gets its gear there, and does
    /// it only once per visit - unless somebody talks it into something else.
    /// </summary>
    [Test]
    public async ValueTask TeamGoesShoppingInTownAsync()
    {
        await using var scenario = await QuestScenario.CreateAsync(BotClassNumbers.DarkKnightNumber, 50).ConfigureAwait(false);
        var lorencia = scenario.Configuration.Maps.Single(map => map.Number == 0);
        await scenario.WarpToAsync(lorencia, 135, 125).ConfigureAwait(false);
        await CreateCompanionsAsync(scenario, 60).ConfigureAwait(false);
        var bot = (await BotTeamHandler.FormAsync(scenario.Player, 1).ConfigureAwait(false)).Members.Single();
        await bot.DrainPendingBotActionsAsync().ConfigureAwait(false);
        var map = scenario.Player.CurrentMap!;
        await bot.WarpToAsync(new ExitGate { Map = lorencia, X1 = 136, X2 = 136, Y1 = 126, Y2 = 126 }).ConfigureAwait(false);
        var armor = GetGear(bot).Where(item => item.Definition!.Group > 5).ToList();
        armor.ForEach(item => item.Durability = 1);
        var time = new TestTimeProvider();
        await using var navigator = new BotNavigator(bot, time);

        await FollowAsync().ConfigureAwait(false);
        Assert.That(bot.PendingBotActions, Is.Empty, "It doesn't stand next to a merchant yet.");
        time.Now += TimeSpan.FromSeconds(5);
        await FollowAsync().ConfigureAwait(false);
        Assert.That(bot.IsWalking, Is.True);
        var merchant = BotShoppingHandler.FindMerchantForTeam(bot, map)!.Value;
        await bot.MoveAsync(merchant).ConfigureAwait(false);
        await FollowAsync().ConfigureAwait(false);
        Assert.That(bot.PendingBotActions, Has.Count.EqualTo(1));
        await bot.DrainPendingBotActionsAsync().ConfigureAwait(false);

        Assert.That(GetGear(bot).Where(item => item.Definition!.Group > 5), Is.Not.Empty.And.All.Matches<Item>(item => item.Durability > item.GetMaximumDurabilityOfOnePiece() * 0.75));
        Assert.That(bot.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));
        armor = GetGear(bot).Where(item => item.Definition!.Group > 5).ToList();
        armor.ForEach(item => item.Durability = 1);
        time.Now += TimeSpan.FromMinutes(5);
        await FollowAsync().ConfigureAwait(false);
        Assert.That(bot.PendingBotActions, Is.Empty);

        BotChoices.Set(bot.Name, new BotChoices { Outfit = BotStyle.GetOutfitStyle(bot.Name) == BotOutfitStyle.Mixed ? BotOutfitStyle.Set : BotOutfitStyle.Mixed });
        try
        {
            await FollowAsync().ConfigureAwait(false);
            time.Now += TimeSpan.FromSeconds(5);
            await bot.MoveAsync(BotShoppingHandler.FindMerchantForTeam(bot, map)!.Value).ConfigureAwait(false);
            await FollowAsync().ConfigureAwait(false);
            Assert.That(bot.PendingBotActions, Has.Count.EqualTo(1), "It goes again, because it wants other gear now.");
            await bot.DrainPendingBotActionsAsync().ConfigureAwait(false);
            time.Now += TimeSpan.FromMinutes(5);
            await FollowAsync().ConfigureAwait(false);
            Assert.That(bot.PendingBotActions, Is.Empty);
        }
        finally
        {
            BotChoices.Set(bot.Name, null);
        }

        async ValueTask FollowAsync()
            => Assert.That(await navigator.TryFollowTeamLeaderAsync(map, true, false, CancellationToken.None).ConfigureAwait(false), Is.True);
    }

    private static List<Item> GetGear(Player bot)
        => bot.Inventory!.Items.Where(item => item.ItemSlot < InventoryConstants.EquippableSlotsCount && item.Definition!.Group < 12).ToList();

    private static async ValueTask<List<BotPlayer>> CreateCompanionsAsync(QuestScenario scenario, int maximumLevel)
    {
        var generator = await BotCompanionTest.CreateGeneratorAsync(scenario).ConfigureAwait(false);
        var characters = await generator.EnsureCompanionsAsync(maximumLevel).ConfigureAwait(false);
        var bots = await BotCompanionTest.SpawnAsync(scenario.GameContext, characters).ConfigureAwait(false);
        return bots.OrderBy(bot => bot.Level).ToList();
    }

    private sealed class TestTimeProvider : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;

        public override DateTimeOffset GetUtcNow() => this.Now;
    }
}
