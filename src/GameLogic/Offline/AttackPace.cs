// <copyright file="AttackPace.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Offline;

using MUnique.OpenMU.DataModel.Configuration;
using MUnique.OpenMU.GameLogic.Attributes;
using MUnique.OpenMU.GameLogic.Bots;

/// <summary>
/// Lets a bot attack as fast as a player with the same character could. The game client only starts the next attack
/// when the animation of the last one is over, so a slow skill like Hellfire takes more than a second.
/// </summary>
internal sealed class AttackPace
{
    /// <summary>The number of frames per second for which the speeds of the animations are made.</summary>
    private const double FramesPerSecond = 25;

    /// <summary>What a point of speed adds to most of the animations.</summary>
    private const double NormalScale = 0.004;

    /// <summary>What a point of speed adds to the animations of most spells, and of the Rage Fighter.</summary>
    private const double SlowScale = 0.002;

    /// <summary>The item group of the bows and crossbows.</summary>
    private const byte BowGroup = 4;

    /// <summary>The time between two actions of a bot. It can't attack more often.</summary>
    private static readonly TimeSpan TimeBetweenActions = TimeSpan.FromMilliseconds(500);

    /// <summary>The attack with a weapon, and the skills which look like it.</summary>
    private static readonly Animation WeaponAnimation = new(7, 0.25, NormalScale);

    private static readonly Animation BowAnimation = new(7, 0.30, NormalScale);

    private static readonly Animation FistAnimation = new(7, 0.60, NormalScale);

    /// <summary>The animation of the spells which don't have their own one.</summary>
    private static readonly Animation SpellAnimation = new(6, 0.29, SlowScale, true);

    private static readonly Animation SpellAnimationOfWomen = new(6, 0.25, NormalScale, true);

    /// <summary>
    /// The skills with an own animation, by their number. The frames come from the player model of the client, the
    /// speeds from its function SetAttackSpeed.
    /// </summary>
    private static readonly Dictionary<short, Animation> SkillAnimations = new()
    {
        [10] = new(18, 0.50, SlowScale, true), // Hellfire
        [12] = new(13, 0.40, SlowScale, true), // Aqua Beam
        [14] = new(13, 0.60, SlowScale, true), // Inferno
        [19] = new(8, 0.30, NormalScale), // Falling Slash
        [20] = new(7, 0.30, NormalScale), // Lunge
        [21] = new(7, 0.27, NormalScale), // Uppercut
        [22] = new(7, 0.30, NormalScale), // Cyclone
        [23] = new(7, 0.24, NormalScale), // Slash
        [40] = new(10, 0.30, 0), // Nova, with the shortest time to charge it
        [41] = new(13, 0.24, NormalScale), // Twisting Slash
        [42] = new(11, 0.38, 0), // Rageful Blow
        [47] = new(9, 0.30, NormalScale), // Impale
        [57] = new(11, 0.40, NormalScale), // Spiral Slash
        [62] = new(11, 0.30, 0), // Earthshake
        [55] = new(13, 0.24, NormalScale), // Fire Slash
        [65] = new(13, 0.40, SlowScale, true), // Electric Spike
        [73] = new(7, 0.20, NormalScale), // Mana Rays
        [215] = new(5, 0.25, SlowScale, true), // Chain Lightning
        [214] = new(6, 0.25, SlowScale, true), // Drain Life
        [223] = new(11, 0.25, 0), // Explosion
        [224] = new(11, 0.25, 0), // Requiem
        [225] = new(11, 0.25, 0), // Pollution
        [230] = new(11, 0.35, SlowScale, true), // Lightning Shock
        [232] = new(11, 0.30, 0), // Strike of Destruction
        [236] = new(14, 0.69, SlowScale, true), // Flame Strike
        [237] = new(13, 0.55, NormalScale, true), // Gigantic Storm
        [260] = new(12, 0.40, SlowScale), // Killing Blow
        [261] = new(10, 0.40, SlowScale), // Beast Uppercut
        [262] = new(15, 0.40, SlowScale), // Chain Drive
        [263] = new(14, 0.30, SlowScale), // Dark Side
        [264] = new(10, 0.30, SlowScale), // Dragon Roar
        [265] = new(10, 0.40, SlowScale), // Dragon Slasher
        [270] = new(10, 0.40, SlowScale), // Phoenix Shot
    };

    /// <summary>
    /// The time until a skill can be used again, by its number. Only the client knows it, from the delay in its skill file,
    /// and doesn't let a player use the skill earlier. Other skills can be used in the meantime.
    /// </summary>
    private static readonly Dictionary<short, TimeSpan> Cooldowns = new()
    {
        [62] = TimeSpan.FromSeconds(10), // Earthshake
        [65] = TimeSpan.FromSeconds(5), // Electric Spike
        [76] = TimeSpan.FromSeconds(1.5), // Plasma Storm
        [223] = TimeSpan.FromSeconds(4), // Explosion
        [224] = TimeSpan.FromSeconds(4), // Requiem
        [225] = TimeSpan.FromSeconds(4), // Pollution
        [262] = TimeSpan.FromSeconds(0.7), // Chain Drive
        [264] = TimeSpan.FromSeconds(0.7), // Dragon Roar
        [265] = TimeSpan.FromSeconds(3), // Dragon Slasher
        [270] = TimeSpan.FromSeconds(1.2), // Phoenix Shot
    };

    private readonly Dictionary<short, DateTime> _usableAgain = new();

    private TimeSpan _pause;

    /// <summary>
    /// Gets the time which an attack of a player takes.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="skill">The skill, or <see langword="null"/> for an attack without one.</param>
    /// <returns>The time until the next attack can start.</returns>
    public static TimeSpan GetDuration(Player player, Skill? skill)
    {
        var animation = GetAnimation(player, skill);
        var speed = player.Attributes?[animation.IsSpell ? Stats.MagicSpeed : Stats.AttackSpeed] ?? 0;
        return TimeSpan.FromSeconds(animation.Frames / ((animation.Speed + (speed * animation.Scale)) * FramesPerSecond));
    }

    /// <summary>
    /// Gets the time which passes on average between two attacks of a bot with the skill.
    /// </summary>
    /// <param name="player">The bot player.</param>
    /// <param name="skill">The skill.</param>
    /// <returns>The time between two attacks.</returns>
    public static TimeSpan GetInterval(Player player, Skill skill)
    {
        var duration = GetDuration(player, skill);
        return duration > TimeBetweenActions ? duration : TimeBetweenActions;
    }

    /// <summary>
    /// Determines whether the last attack is over.
    /// </summary>
    /// <param name="lastAttack">The time of the last attack.</param>
    /// <param name="now">The current time.</param>
    /// <returns><c>true</c>, if the bot can attack again.</returns>
    public bool IsReady(DateTime lastAttack, DateTime now) => now >= lastAttack + this._pause;

    /// <summary>
    /// Notes an attack. A bot acts only every half second, so it usually attacks a bit later than a player would.
    /// This time isn't lost: the next attack may come earlier.
    /// </summary>
    /// <param name="lastAttack">The time of the attack before this one.</param>
    /// <param name="now">The current time.</param>
    /// <param name="duration">The duration of this attack.</param>
    public void Attack(DateTime lastAttack, DateTime now, TimeSpan duration)
    {
        var delay = now - (lastAttack + this._pause);
        this._pause = delay > TimeSpan.Zero && delay < TimeBetweenActions ? duration - delay : duration;
    }

    /// <summary>
    /// Determines whether the skill can't be used yet, because its last use is too recent.
    /// </summary>
    /// <param name="skill">The skill.</param>
    /// <param name="now">The current time.</param>
    /// <returns><c>true</c>, if a player would have to wait or use another skill.</returns>
    public bool IsCoolingDown(Skill skill, DateTime now)
        => this._usableAgain.TryGetValue(skill.GetBaseSkill().Number, out var usableAgain) && now < usableAgain;

    /// <summary>
    /// Notes the use of a skill, so that it can't be used again too early.
    /// </summary>
    /// <param name="skill">The skill.</param>
    /// <param name="now">The current time.</param>
    public void StartCooldown(Skill skill, DateTime now)
    {
        var number = skill.GetBaseSkill().Number;
        if (Cooldowns.TryGetValue(number, out var cooldown))
        {
            this._usableAgain[number] = now + cooldown;
        }
    }

    private static Animation GetAnimation(Player player, Skill? skill)
    {
        if (skill is not null)
        {
            if (SkillAnimations.TryGetValue(skill.GetBaseSkill().Number, out var animation))
            {
                return animation;
            }

            if (skill.DamageType is DamageType.Wizardry or DamageType.Curse)
            {
                var isWoman = player.SelectedCharacter?.CharacterClass?.Number
                    is BotClassNumbers.FairyElfNumber or BotClassNumbers.MuseElfNumber or BotClassNumbers.HighElfNumber
                    or BotClassNumbers.SummonerNumber or BotClassNumbers.BloodySummonerNumber or BotClassNumbers.DimensionMasterNumber;
                return isWoman ? SpellAnimationOfWomen : SpellAnimation;
            }
        }

        var left = player.Inventory?.GetItem(InventoryConstants.LeftHandSlot)?.Definition;
        var right = player.Inventory?.GetItem(InventoryConstants.RightHandSlot)?.Definition;
        if (left?.Group == BowGroup || right?.Group == BowGroup)
        {
            return BowAnimation;
        }

        return left is null && right is not { Group: < BowGroup } ? FistAnimation : WeaponAnimation;
    }

    /// <summary>
    /// An animation of an attack.
    /// </summary>
    /// <param name="Frames">The number of its frames.</param>
    /// <param name="Speed">How many of them are shown each time when the client draws, if the character has no speed.</param>
    /// <param name="Scale">What each point of speed adds to it.</param>
    /// <param name="IsSpell">Whether the magic speed counts, and not the attack speed.</param>
    private readonly record struct Animation(int Frames, double Speed, double Scale, bool IsSpell = false);
}
