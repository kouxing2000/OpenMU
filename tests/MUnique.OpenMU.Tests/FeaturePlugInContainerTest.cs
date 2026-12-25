// <copyright file="FeaturePlugInContainerTest.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Tests;

using Microsoft.Extensions.Logging.Abstractions;
using MUnique.OpenMU.GameLogic;
using MUnique.OpenMU.GameLogic.Bots;
using MUnique.OpenMU.GameLogic.PlugIns;
using MUnique.OpenMU.PlugIns;

/// <summary>
/// Tests for the <see cref="FeaturePlugInContainer"/>.
/// </summary>
[TestFixture]
public class FeaturePlugInContainerTest
{
    /// <summary>
    /// Tests that a feature which gets activated while the server runs is the same instance as at its other
    /// plugin points. Otherwise, the periodic task fills one instance, and everyone else asks an empty one.
    /// </summary>
    /// <param name="isActiveAtStart">If set to <c>true</c>, the feature is already active when the container is created.</param>
    [TestCase(true)]
    [TestCase(false)]
    public void FeatureIsSameInstanceAtAllPlugInPoints(bool isActiveAtStart)
    {
        var manager = new PlugInManager(null, NullLoggerFactory.Instance, null, null);
        manager.RegisterPlugIn<IFeaturePlugIn, BotGuildPlugIn>();
        manager.RegisterPlugIn<IPeriodicTaskPlugIn, BotGuildPlugIn>();
        if (!isActiveAtStart)
        {
            manager.DeactivatePlugIn<BotGuildPlugIn>();
        }

        using var container = new FeaturePlugInContainer(manager);
        Assert.That(container.GetPlugIn<BotGuildPlugIn>(), isActiveAtStart ? Is.Not.Null : Is.Null);

        manager.ActivatePlugIn<BotGuildPlugIn>();

        Assert.That(container.GetPlugIn<BotGuildPlugIn>(), Is.Not.Null);
        Assert.That(container.GetPlugIn<BotGuildPlugIn>(), Is.SameAs(manager.GetActivePlugInsOf<IPeriodicTaskPlugIn>().Single()));
    }

    /// <summary>
    /// Tests that a feature keeps its instance, and with it its state, when it's switched off and on again.
    /// </summary>
    [Test]
    public void FeatureKeepsInstanceWhenSwitchedOffAndOn()
    {
        var manager = new PlugInManager(null, NullLoggerFactory.Instance, null, null);
        manager.RegisterPlugIn<IFeaturePlugIn, BotGuildPlugIn>();
        using var container = new FeaturePlugInContainer(manager);
        var plugIn = container.GetPlugIn<BotGuildPlugIn>();

        manager.DeactivatePlugIn<BotGuildPlugIn>();
        Assert.That(container.GetPlugIn<BotGuildPlugIn>(), Is.Null);
        manager.ActivatePlugIn<BotGuildPlugIn>();

        Assert.That(container.GetPlugIn<BotGuildPlugIn>(), Is.Not.Null.And.SameAs(plugIn));
    }
}
