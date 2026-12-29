// <copyright file="VisibleMoneyAmountTest.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Tests;

using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using MUnique.OpenMU.AttributeSystem;
using MUnique.OpenMU.GameLogic;
using MUnique.OpenMU.GameLogic.Attributes;
using MUnique.OpenMU.GameLogic.Views.World;
using MUnique.OpenMU.Pathfinding;
using NUnit.Framework;

/// <summary>
/// Tests that the amount which is shown for money on the ground is the one which the observing player receives for it.
/// </summary>
[TestFixture]
public class VisibleMoneyAmountTest
{
    private static readonly Point DropPosition = new(100, 100);

    /// <summary>
    /// Tests that the shown amount is exactly the money which the pick up pays, including the rounding.
    /// </summary>
    /// <param name="amount">The amount on the ground.</param>
    /// <param name="rate">The money rate of the player.</param>
    [Test]
    public async Task VisibleAmountIsWhatThePickUpPaysAsync(
        [Values(1u, 39u, 40u, 5733u, 16_777_217u, 4_000_000_000u)] uint amount,
        [Values(0.025f, 0.5012f, 1f, 1.4f)] float rate)
    {
        var player = await CreatePlayerAsync(rate).ConfigureAwait(false);
        player.GameContext.Configuration.MaximumInventoryMoney = int.MaxValue;
        player.Money = 0;
        var money = new DroppedMoney(amount, DropPosition, player.CurrentMap!);

        var visibleAmount = await GetShownAmountAsync(player, money, true).ConfigureAwait(false);
        await money.TryPickUpByAsync(player).ConfigureAwait(false);

        Assert.That(visibleAmount, Is.EqualTo((uint)player.Money));
    }

    /// <summary>
    /// Tests that every observer gets the amount with its own money rate, for a fresh drop
    /// and for money which was already on the ground when it comes into range.
    /// </summary>
    /// <param name="isFreshDrop">If set to <c>true</c>, it's a fresh drop.</param>
    [Test]
    public async Task EveryObserverSeesItsOwnAmountAsync([Values] bool isFreshDrop)
    {
        var first = await CreatePlayerAsync(1f).ConfigureAwait(false);
        var second = await CreatePlayerAsync(1.5f, first.GameContext).ConfigureAwait(false);
        var money = new DroppedMoney(1000, DropPosition, first.CurrentMap!);

        Assert.That(await GetShownAmountAsync(first, money, isFreshDrop).ConfigureAwait(false), Is.EqualTo(1000u));
        Assert.That(await GetShownAmountAsync(second, money, isFreshDrop).ConfigureAwait(false), Is.EqualTo(1500u));
        Assert.That(money.Amount, Is.EqualTo(1000u));
    }

    /// <summary>
    /// Tests that a party member sees its own share of the money, and that this is what the pick up pays, no matter who does it.
    /// </summary>
    /// <param name="hasShares">If set to <c>true</c>, the party earned the money, which is split by the experience then.</param>
    [Test]
    public async Task PartyMemberSeesItsShareAsync([Values] bool hasShares)
    {
        var first = await CreatePlayerAsync(1f).ConfigureAwait(false);
        var second = await CreatePlayerAsync(1.5f, first.GameContext).ConfigureAwait(false);
        var absent = await CreatePlayerAsync(1f, first.GameContext).ConfigureAwait(false);
        first.GameContext.Configuration.MaximumInventoryMoney = int.MaxValue;
        first.Money = 0;
        second.Money = 0;
        var party = new Party(new PartyManager(5, NullLogger<Party>.Instance), 5, NullLogger<Party>.Instance);
        await party.AddAsync(first).ConfigureAwait(false);
        await party.AddAsync(second).ConfigureAwait(false);
        var money = new DroppedMoney(1001, DropPosition, first.CurrentMap!, hasShares ? [new MoneyShare(first, 600), new MoneyShare(second, 201), new MoneyShare(absent, 200)] : null);

        var visibleForFirst = await GetShownAmountAsync(first, money, true).ConfigureAwait(false);
        var visibleForSecond = await GetShownAmountAsync(second, money, false).ConfigureAwait(false);
        await money.TryPickUpByAsync(second).ConfigureAwait(false);

        Assert.That(visibleForFirst, Is.EqualTo((uint)first.Money));
        Assert.That(visibleForSecond, Is.EqualTo((uint)second.Money));
        Assert.That(visibleForFirst, hasShares ? Is.GreaterThan(700u) : Is.InRange(500u, 501u));
    }

    private static async ValueTask<Player> CreatePlayerAsync(float moneyRate, IGameContext? gameContext = null)
    {
        var player = gameContext is null
            ? await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false)
            : await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        player.Attributes!.AddElement(new SimpleElement(moneyRate, AggregateType.Multiplicate), Stats.MoneyAmountRate);
        return player;
    }

    private static async ValueTask<uint> GetShownAmountAsync(Player player, DroppedMoney money, bool isFreshDrop)
    {
        uint? shownAmount = null;
        Mock.Get(player.ViewPlugIns.GetPlugIn<IShowMoneyDropPlugIn>()!)
            .Setup(view => view.ShowMoneyAsync(money.Id, isFreshDrop, It.IsAny<uint>(), money.Position))
            .Callback((ushort _, bool _, uint amount, Point _) => shownAmount = amount)
            .Returns(ValueTask.CompletedTask);

        var adapter = new ObserverToWorldViewAdapter(player, 12);
        if (isFreshDrop)
        {
            await adapter.LocateableAddedAsync(money).ConfigureAwait(false);
        }
        else
        {
            await adapter.NewLocateablesInScopeAsync([money]).ConfigureAwait(false);
        }

        Assert.That(shownAmount, Is.Not.Null, "The money wasn't shown to the player.");
        return shownAmount!.Value;
    }
}
