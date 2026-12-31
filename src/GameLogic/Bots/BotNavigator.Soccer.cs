// <copyright file="BotNavigator.Soccer.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

using System.Threading;
using MUnique.OpenMU.DataModel.Configuration;
using MUnique.OpenMU.GameLogic.NPC;
using MUnique.OpenMU.GameLogic.Offline;
using MUnique.OpenMU.GameLogic.PlayerActions.Skills;
using MUnique.OpenMU.GameLogic.Views.World;
using MUnique.OpenMU.Pathfinding;

/// <content>
/// The behavior of a bot in a soccer match.
/// </content>
internal sealed partial class BotNavigator
{
    /// <summary>
    /// The number of the animation of a normal attack.
    /// </summary>
    private const byte KickAnimation = 120;

    /// <summary>
    /// The least time in milliseconds between two kicks of a bot.
    /// </summary>
    private const int MinimumKickPause = 900;

    /// <summary>
    /// The highest time in milliseconds between two kicks of a bot.
    /// </summary>
    private const int MaximumKickPause = 1500;

    /// <summary>
    /// The highest number of tiles by which a bot misjudges the value of a kick.
    /// </summary>
    private const double MaximumInaccuracy = 1.5;

    /// <summary>
    /// The highest range of a skill of the close combat.
    /// </summary>
    private const int CloseCombatRange = 3;

    /// <summary>
    /// How long a bot can't kick the ball after it attacked an opponent.
    /// </summary>
    private static readonly TimeSpan AttackDuration = TimeSpan.FromMilliseconds(500);

    private BotSoccerMatch? _soccerMatch;
    private DateTime _nextKickUtc;

    /// <summary>
    /// Determines whether a skill is suitable to kick the ball into a certain direction: it's aimed at one
    /// target, shoots in a line, or belongs to the close combat, like Twisting Slash. The ones which hit
    /// everything in a wide area, like Evil Spirit, may hit the ball again after it moved, so nobody knows
    /// where it ends up.
    /// </summary>
    /// <param name="skill">The skill.</param>
    /// <returns><c>true</c>, if the skill is suitable; otherwise, <c>false</c>.</returns>
    internal static bool IsKickSkill(Skill skill)
        => skill is { Range: > 0, MovesTarget: false }
           && BotProgression.IsAttackSkill(skill)
           && (IsLineSkill(skill) || !BotProgression.IsAreaSkill(skill) || skill.Range <= CloseCombatRange)
           && !BotProgression.IsCastleSiegeOnly(skill)
           && !BotProgression.RequiresPet(skill)
           && !BotProgression.RequiresMount(skill);

    /// <summary>
    /// Lets the bot play soccer: it goes to the field, kicks the ball towards the goal of the opponents,
    /// guards the own goal, or supports the ones at the ball.
    /// </summary>
    /// <param name="map">The current map.</param>
    /// <param name="cancellationToken">The token which aborts the travel wait on shutdown.</param>
    /// <returns><c>true</c>, if the bot takes part in a match, so that its own routine has to wait.</returns>
    internal async ValueTask<bool> TryPlaySoccerAsync(GameMap map, CancellationToken cancellationToken)
    {
        if (this._player.SoccerMatch is not { } match)
        {
            this._soccerMatch = null;
            return false;
        }

        // Standing in the goal is not "stuck".
        this._lastMoveUtc = DateTime.UtcNow;
        if (!ReferenceEquals(this._soccerMatch, match))
        {
            this._soccerMatch = match;
            this._player.HuntingSpot = null;
            this.AbandonErrands();
        }

        if (!match.IsActive)
        {
            // The bot is about to be sent back to where it was.
            return true;
        }

        if (!ReferenceEquals(map, match.Map))
        {
            var place = match.GetKickOffPlace(this._player);
            await this._player.WarpToAsync(new ExitGate { Map = match.Map.Definition, X1 = place.X, X2 = place.X, Y1 = place.Y, Y2 = place.Y }).ConfigureAwait(false);
            return true;
        }

        if (this._player.IsWalking || match.Ball is not { } ball)
        {
            return true;
        }

        if (DateTime.UtcNow < match.KickOffUtc)
        {
            await this.RunToAsync(map, match.GetKickOffPlace(this._player), cancellationToken).ConfigureAwait(false);
        }
        else if (match.GetPlaceWithoutBall(this._player, ball.Position) is { } placeWithoutBall)
        {
            await this.RunToAsync(map, placeWithoutBall, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            await this.PlayBallAsync(map, match, ball, cancellationToken).ConfigureAwait(false);
        }

        return true;
    }

    /// <summary>
    /// Determines whether the skill is an area skill which shoots in a line from the player to the target.
    /// </summary>
    private static bool IsLineSkill(Skill skill)
        => BotProgression.IsAreaSkill(skill) && skill.AreaSkillSettings is { UseFrustumFilter: true };

    private async ValueTask PlayBallAsync(GameMap map, BotSoccerMatch match, SoccerBall ball, CancellationToken cancellationToken)
    {
        var grid = map.Terrain.AIgrid;
        var (ownGoal, targetGoal) = (match.GetOwnGoal(this._player), match.GetTargetGoal(this._player));
        var ballPosition = ball.Position;
        var skill = this.FindKickSkill();
        var range = Math.Clamp((int)(skill?.Skill?.Range ?? 0), BotSoccerTactics.KickRange, BotSoccerTactics.MaximumKickRange);
        var kick = BotSoccerTactics.FindKick(grid, ballPosition, this._player.Position, ownGoal, targetGoal, range, skill is not null, () => Rand.NextInt(0, 100) / 100.0 * MaximumInaccuracy);
        if (kick?.StandingPlace == this._player.Position
            || BotSoccerTactics.IsGoodPlaceToKick(grid, ballPosition, this._player.Position, ownGoal, targetGoal, range, skill is not null))
        {
            if (DateTime.UtcNow >= this._nextKickUtc && DateTime.UtcNow - this._player.LastAttackUtc >= AttackDuration)
            {
                this._nextKickUtc = DateTime.UtcNow.AddMilliseconds(Rand.NextInt(MinimumKickPause, MaximumKickPause + 1));
                await this.KickAsync(ball, skill).ConfigureAwait(false);
            }

            return;
        }

        await this.RunToAsync(map, kick?.StandingPlace ?? ballPosition, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Finds the skill with which the bot kicks the ball, because it flies further that way: the one with the
    /// highest range, and among those preferably one which shoots in a line, like Aqua Beam or Penetration.
    /// </summary>
    /// <returns>The skill, or <c>null</c> if the bot has none for that.</returns>
    private SkillEntry? FindKickSkill()
        => this._player.SkillList?.Skills
            .Where(entry => entry.Skill is { } skill
                            && IsKickSkill(skill)
                            && BotProgression.HasWeaponForSkill(this._player, skill)
                            && BotProgression.MeetsRequirements(skill, attribute => this._player.Attributes?[attribute])
                            && this._player.HasEnoughResources(entry))
            .OrderByDescending(entry => Math.Min((int)entry.Skill!.Range, BotSoccerTactics.MaximumKickRange))
            .ThenByDescending(entry => IsLineSkill(entry.Skill!))
            .ThenByDescending(entry => !BotProgression.IsAreaSkill(entry.Skill!))
            .ThenByDescending(entry => entry.Skill!.AttackDamage)
            .FirstOrDefault();

    private async ValueTask KickAsync(SoccerBall ball, SkillEntry? skillEntry)
    {
        this._player.Rotation = this._player.GetDirectionTo(ball);
        if (skillEntry?.Skill is not { } skill)
        {
            await this._player.ForEachWorldObserverAsync<IShowAnimationPlugIn>(
                p => p.ShowAnimationAsync(this._player, KickAnimation, ball, this._player.Rotation),
                includeThis: true).ConfigureAwait(false);
        }
        else if (!await this._player.TryConsumeForSkillAsync(skillEntry).ConfigureAwait(false))
        {
            return;
        }
        else if (BotProgression.IsAreaSkill(skill))
        {
            var rotation = AreaSkillTargetSelector.ConvertAngleToRotation((float)this._player.Position.GetAngleDegreeTo(ball.Position));
            await this._player.ForEachWorldObserverAsync<IShowAreaSkillAnimationPlugIn>(
                p => p.ShowAreaSkillAnimationAsync(this._player, skill, ball.Position, rotation),
                includeThis: true).ConfigureAwait(false);
        }
        else
        {
            await this._player.ForEachWorldObserverAsync<IShowSkillAnimationPlugIn>(
                p => p.ShowSkillAnimationAsync(this._player, ball, skill, true),
                includeThis: true).ConfigureAwait(false);
        }

        // The skill hits nothing but the ball, and only once: the players around it are no targets in this
        // match. Skills which carry the player to the target don't do that here, so the bot keeps its place.
        await ball.AttackByAsync(this._player, skillEntry, false).ConfigureAwait(false);
    }

    private async ValueTask RunToAsync(GameMap map, Point place, CancellationToken cancellationToken)
    {
        // The ball moves all the time, so an old route is of no use.
        this._travelPath = null;
        await this.TravelTowardAsync(map, place, cancellationToken).ConfigureAwait(false);
    }
}
