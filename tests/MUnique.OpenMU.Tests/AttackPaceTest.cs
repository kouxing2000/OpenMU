// <copyright file="AttackPaceTest.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Tests;

using MUnique.OpenMU.DataModel.Configuration;
using MUnique.OpenMU.GameLogic.Attributes;
using MUnique.OpenMU.GameLogic.Bots;
using MUnique.OpenMU.GameLogic.Offline;
using MUnique.OpenMU.Tests.QuestScenarios;

/// <summary>
/// Tests that a bot doesn't attack faster than a player could, see <see cref="AttackPace"/>.
/// </summary>
[TestFixture]
internal class AttackPaceTest
{
    private static readonly DateTime Start = new(2026, 12, 28, 12, 0, 0, DateTimeKind.Utc);

    /// <summary>
    /// Tests how often a bot attacks, when it acts every half second.
    /// </summary>
    /// <param name="duration">The duration of the attack in milliseconds.</param>
    /// <param name="expectedAttacks">The expected number of attacks within a minute.</param>
    [TestCase(1333, 45)]
    [TestCase(750, 80)]
    [TestCase(500, 120)]
    [TestCase(300, 120)]
    public void BotAttacksAsOftenAsPlayer(int duration, int expectedAttacks)
    {
        var pace = new AttackPace();
        var lastAttack = DateTime.MinValue;
        var attacks = 0;
        for (var now = Start; now < Start.AddMinutes(1); now = now.AddMilliseconds(500))
        {
            if (pace.IsReady(lastAttack, now))
            {
                pace.Attack(lastAttack, now, TimeSpan.FromMilliseconds(duration));
                lastAttack = now;
                attacks++;
            }
        }

        Assert.That(attacks, Is.EqualTo(expectedAttacks).Within(1));
    }

    /// <summary>
    /// Tests that a bot which rested can't attack several times at once afterwards.
    /// </summary>
    [Test]
    public void RestIsNotSaved()
    {
        var pace = new AttackPace();
        pace.Attack(DateTime.MinValue, Start, TimeSpan.FromSeconds(1));
        var afterRest = Start.AddMinutes(1);
        Assert.That(pace.IsReady(Start, afterRest), Is.True);

        pace.Attack(Start, afterRest, TimeSpan.FromSeconds(1));
        Assert.That(pace.IsReady(afterRest, afterRest.AddMilliseconds(999)), Is.False);
        Assert.That(pace.IsReady(afterRest, afterRest.AddSeconds(1)), Is.True);
    }

    /// <summary>
    /// Tests that a skill of a summoner's book can be used every four seconds only, but other skills in the meantime.
    /// </summary>
    [Test]
    public void SkillCoolsDown()
    {
        var requiem = new Skill { Number = 224 };
        var drainLife = new Skill { Number = 214 };
        var pace = new AttackPace();
        Assert.That(pace.IsCoolingDown(requiem, Start), Is.False);

        pace.StartCooldown(requiem, Start);
        pace.StartCooldown(drainLife, Start);
        Assert.That(pace.IsCoolingDown(requiem, Start.AddSeconds(3.9)), Is.True);
        Assert.That(pace.IsCoolingDown(requiem, Start.AddSeconds(4)), Is.False);
        Assert.That(pace.IsCoolingDown(drainLife, Start), Is.False);
    }

    /// <summary>
    /// Tests that the duration depends on the skill and on the speed of the character, like in the game client.
    /// </summary>
    [Test]
    public async ValueTask DurationDependsOnSkillAndSpeedAsync()
    {
        await using var scenario = await QuestScenario.CreateAsync(BotClassNumbers.DarkWizardNumber, 50).ConfigureAwait(false);
        var player = scenario.Player;
        var hellfire = scenario.Configuration.Skills.Single(skill => skill.Number == 10);
        var twister = scenario.Configuration.Skills.Single(skill => skill.Number == 8);
        var speed = player.Attributes![Stats.MagicSpeed];

        var slow = AttackPace.GetDuration(player, hellfire);
        Assert.That(slow.TotalMilliseconds, Is.EqualTo(18 / ((0.5 + (speed * 0.002)) * 25) * 1000).Within(1));
        Assert.That(slow.TotalSeconds, Is.GreaterThan(1.2), "Hellfire is a slow skill.");
        Assert.That(AttackPace.GetDuration(player, twister), Is.LessThan(slow));

        player.Attributes.AddElement(new AttributeSystem.SimpleElement(100, AttributeSystem.AggregateType.AddRaw), Stats.MagicSpeed);
        Assert.That(AttackPace.GetDuration(player, hellfire), Is.LessThan(slow), "A faster character casts faster.");
    }
}
