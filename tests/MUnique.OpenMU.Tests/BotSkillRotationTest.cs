// <copyright file="BotSkillRotationTest.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Tests;

using MUnique.OpenMU.DataModel.Configuration;
using MUnique.OpenMU.DataModel.Entities;
using MUnique.OpenMU.GameLogic.Bots;
using BasicModel = MUnique.OpenMU.Persistence.BasicModel;

/// <summary>
/// Tests the skills with which a bot hunts on a day, see <see cref="BotSkillRotation"/>.
/// </summary>
[TestFixture]
internal class BotSkillRotationTest
{
    private const short EnergyBall = 17;

    private const short FireBall = 4;

    private const short Meteorite = 2;

    private const short Flame = 5;

    private const short Twister = 8;

    private const short EvilSpirit = 9;

    private const short Hellfire = 10;

    private const short AquaBeam = 12;

    private const short Decay = 38;

    private const short IceStorm = 39;

    private static readonly DateTime Noon = new DateTime(2027, 1, 1, 12, 0, 0, DateTimeKind.Local).ToUniversalTime();

    private static readonly DateOnly Day = new(2027, 1, 1);

    private static readonly string[] Names = Enumerable.Range(1, 200).Select(i => $"Bot{i}").ToArray();

    /// <summary>
    /// Tests that a wizard likes three to five skills on a day, and that Fire Ball isn't one of them when he knows
    /// better spells.
    /// </summary>
    [Test]
    public void BotLikesThreeToFiveSkillsOnADay()
    {
        var sets = Names.Select(name => GetSkills(name, CreateWizard(), Day)).ToList();
        Assert.That(sets.Select(set => set.Length).Distinct(), Is.EquivalentTo(new[] { 3, 4, 5 }));
        Assert.That(sets.SelectMany(set => set).Distinct(), Is.EquivalentTo(new[] { Flame, Twister, EvilSpirit, Hellfire, AquaBeam, Decay, IceStorm }));
        Assert.That(sets.Select(set => string.Join(',', set.Order())).Distinct().Count(), Is.GreaterThan(50), "The bots should differ from each other.");
    }

    /// <summary>
    /// Tests that the bot has the same skills for the whole day, and others on most of the next days.
    /// </summary>
    [Test]
    public void SkillsChangeWithTheDay()
    {
        var days = Enumerable.Range(0, 30).Select(i => string.Join(',', GetSkills("Bot1", CreateWizard(), Day.AddDays(i)).Order())).ToList();
        Assert.That(GetSkills("Bot1", CreateWizard(), Day), Is.EqualTo(GetSkills("Bot1", CreateWizard(), Day)));
        Assert.That(days.Distinct().Count(), Is.GreaterThan(15));
    }

    /// <summary>
    /// Tests that a beginner uses the first spells, because he doesn't know better ones yet.
    /// </summary>
    [Test]
    public void BeginnerUsesFirstSpells()
    {
        var beginner = new[] { Create(EnergyBall, 3, 100, 1), Create(FireBall, 8, 105, 1), Create(Meteorite, 21, 118, 1), Create(Flame, 25, 122, 1) };
        foreach (var name in Names)
        {
            Assert.That(GetSkills(name, beginner, Day), Is.EquivalentTo(new[] { FireBall, Meteorite, Flame }));
        }
    }

    /// <summary>
    /// Tests that the bot stays with a skill for a while, and uses each of the skills of the day within an hour.
    /// </summary>
    [Test]
    public void BotChangesItsSkillNowAndThen()
    {
        foreach (var name in Names.Take(20))
        {
            var skills = new List<short>();
            var changes = new List<int>();
            var rotation = new BotSkillRotation();
            for (var second = 0; second < 3600; second++)
            {
                var skill = rotation.Choose(name, CreateWizard(), 2, Noon.AddSeconds(second))!.Skill!.Number;
                if (skills.Count == 0 || skills[^1] != skill)
                {
                    skills.Add(skill);
                    changes.Add(second);
                }
            }

            Assert.That(skills.Distinct(), Is.EquivalentTo(GetSkills(name, CreateWizard(), Day)));
            var durations = changes.Zip(changes.Skip(1), (start, end) => end - start).ToList();
            Assert.That(durations.Min(), Is.GreaterThanOrEqualTo(8));
            Assert.That(durations.Max(), Is.LessThanOrEqualTo(46));
        }
    }

    /// <summary>
    /// Tests that the bot doesn't try a skill for a single target in the middle of a pack, although it likes it today.
    /// </summary>
    [Test]
    public void BotHitsAPackWithAreaSkills()
    {
        const short fireBurst = 61;
        const short fireScream = 78;
        const short chaoticDiseier = 238;
        var options = new[] { Create(fireBurst, 100, 500, 1), Create(fireScream, 130, 550, 5), Create(chaoticDiseier, 190, 600, 2) };
        foreach (var name in Names.Take(20))
        {
            Assert.That(ChooseForAnHour(name, options, 1), Is.EquivalentTo(new[] { fireBurst, fireScream, chaoticDiseier }));
            Assert.That(ChooseForAnHour(name, options, 5), Is.EquivalentTo(new[] { fireScream, chaoticDiseier }));
        }
    }

    /// <summary>
    /// Tests that none of the skills of the day is chosen when all of them are too weak for the situation. The bot
    /// takes its strongest one then, see <see cref="BotSkillChoiceTest"/>.
    /// </summary>
    [Test]
    public void SkillsOfTheDayMayBeTooWeak()
    {
        var options = CreateWizard();
        var name = Enumerable.Range(1, 5000)
            .Select(i => $"Bot{i}")
            .First(name => !GetSkills(name, options, Day).Intersect([EvilSpirit, Hellfire, Decay, IceStorm]).Any());
        Assert.That(new BotSkillRotation().Choose(name, options, 1, Noon), Is.Not.Null);
        Assert.That(new BotSkillRotation().Choose(name, options, 5, Noon), Is.Null);
        Assert.That(new BotSkillRotation().Choose(name, [], 1, Noon), Is.Null);
    }

    /// <summary>
    /// Tests that a bot uses another skill while it can't use its current one, and comes back to it.
    /// </summary>
    [Test]
    public void BotComesBackToItsSkillAfterCooldown()
    {
        var options = CreateWizard();
        foreach (var name in Names.Take(20))
        {
            var rotation = new BotSkillRotation();
            var current = rotation.Choose(name, options, 2, Noon)!;
            var coolingDown = options.Select(option => ReferenceEquals(option.Entry, current) ? option with { IsUsable = false } : option).ToList();
            var other = rotation.Choose(name, coolingDown, 2, Noon.AddSeconds(1));
            Assert.That(other, Is.Not.Null.And.Not.SameAs(current));
            Assert.That(rotation.Choose(name, coolingDown, 2, Noon.AddSeconds(2)), Is.SameAs(other));
            Assert.That(rotation.Choose(name, options, 2, Noon.AddSeconds(3)), Is.SameAs(current));
        }
    }

    private static short[] GetSkills(string name, IReadOnlyList<BotSkillRotation.Option> options, DateOnly day)
        => BotSkillRotation.GetSkillsOfTheDay(name, options, day).Select(option => option.Number).ToArray();

    private static short[] ChooseForAnHour(string name, IReadOnlyList<BotSkillRotation.Option> options, int targets)
    {
        var rotation = new BotSkillRotation();
        return Enumerable.Range(0, 3600)
            .Select(second => rotation.Choose(name, options, targets, Noon.AddSeconds(second))!.Skill!.Number)
            .Distinct()
            .ToArray();
    }

    private static IReadOnlyList<BotSkillRotation.Option> CreateWizard()
        =>
        [
            Create(EnergyBall, 3, 800, 1),
            Create(FireBall, 8, 805, 1),
            Create(Meteorite, 21, 820, 1),
            Create(Flame, 25, 825, 1),
            Create(Twister, 35, 835, 2),
            Create(EvilSpirit, 45, 845, 5),
            Create(Hellfire, 120, 530, 5),
            Create(AquaBeam, 80, 560, 2),
            Create(Decay, 95, 895, 5),
            Create(IceStorm, 80, 880, 3),
        ];

    private static BotSkillRotation.Option Create(short number, int damage, float score, int maximumTargets)
    {
        var skill = new BasicModel.Skill
        {
            Number = number,
            AttackDamage = damage,
            NumberOfHitsPerAttack = 1,
            SkillType = maximumTargets == 1 ? SkillType.DirectHit : SkillType.AreaSkillAutomaticHits,
        };
        return new BotSkillRotation.Option(new SkillEntry { Skill = skill }, score, maximumTargets, true);
    }
}
