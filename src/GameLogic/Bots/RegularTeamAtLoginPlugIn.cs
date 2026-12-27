// <copyright file="RegularTeamAtLoginPlugIn.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using MUnique.OpenMU.GameLogic.Offline;
using MUnique.OpenMU.GameLogic.PlugIns;
using MUnique.OpenMU.PlugIns;

/// <summary>
/// Brings the regular team of a character (see <see cref="BotRegularTeam"/>) into its party whenever it enters the
/// game, so that the player always grows together with the same bots, without calling them each time.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.RegularTeamAtLoginPlugIn_Name), Description = nameof(PlugInResources.RegularTeamAtLoginPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("C1F0B7D2-5A3E-4E67-9B84-60D2A7E3F915")]
public sealed class RegularTeamAtLoginPlugIn : IPlayerStateChangedPlugIn, IPeriodicTaskPlugIn
{
    /// <summary>
    /// The time until the first call. The player gets the old party back before, if it still exists.
    /// </summary>
    internal static readonly TimeSpan FirstCallDelay = TimeSpan.FromSeconds(2);

    /// <summary>
    /// The time between two calls, as long as somebody is missing.
    /// </summary>
    internal static readonly TimeSpan CallInterval = TimeSpan.FromSeconds(3);

    /// <summary>
    /// How long missing bots are called. After a start of the server, it takes a while until all of them are in the game.
    /// </summary>
    internal static readonly TimeSpan MaximumWaitTime = TimeSpan.FromMinutes(3);

    private readonly ConcurrentDictionary<Player, Call> _calls = new();

    /// <inheritdoc />
    public ValueTask PlayerStateChangedAsync(Player player, State previousState, State currentState)
    {
        if (previousState == PlayerState.CharacterSelection
            && currentState == PlayerState.EnteredWorld
            && player is not OfflinePlayer
            && BotRegularTeam.IsActive(player.GameContext))
        {
            var now = DateTime.UtcNow;
            this._calls[player] = new Call(now + FirstCallDelay, now + MaximumWaitTime);
        }

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public ValueTask ExecuteTaskAsync(GameContext gameContext) => this.UpdateAsync(gameContext, DateTime.UtcNow);

    /// <inheritdoc />
    public void ForceStart()
    {
        // The calls don't have a schedule.
    }

    /// <summary>
    /// Stops the call for the team of a player who decided differently, e.g. by a command.
    /// </summary>
    /// <param name="player">The player.</param>
    internal static void Cancel(Player player)
    {
        foreach (var plugIn in player.GameContext.PlugInManager.GetActivePlugInsOf<IPlayerStateChangedPlugIn>().OfType<RegularTeamAtLoginPlugIn>())
        {
            plugIn._calls.TryRemove(player, out _);
        }
    }

    /// <summary>
    /// Calls the regular teams of the players who entered the game a moment ago.
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    /// <param name="now">The current time.</param>
    internal async ValueTask UpdateAsync(IGameContext gameContext, DateTime now)
    {
        foreach (var (player, call) in this._calls.Where(entry => ReferenceEquals(entry.Key.GameContext, gameContext) && entry.Value.NextUtc <= now).ToList())
        {
            var isDone = now > call.EndUtc;
            try
            {
                isDone |= await CallAsync(player).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                isDone = true;
                player.Logger.LogError(ex, "Couldn't call the regular team of '{Player}'.", player.Name);
            }

            if (isDone)
            {
                this._calls.TryRemove(new(player, call));
            }
            else
            {
                this._calls.TryUpdate(player, call with { NextUtc = now + CallInterval }, call);
            }
        }
    }

    /// <summary>
    /// Calls the bots of the regular team which aren't in the party yet.
    /// </summary>
    /// <returns><c>true</c>, if there is nobody left to call.</returns>
    private static async ValueTask<bool> CallAsync(Player player)
    {
        if (player.SelectedCharacter is not { } character
            || await BotRegularTeam.CountAsync(player.GameContext, character.Id).ConfigureAwait(false) is not (> 0 and var count))
        {
            return true;
        }

        var result = await BotTeamHandler.FormAsync(player, null, true).ConfigureAwait(false);
        if (result.Joined.Count > 0)
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.TeamFormedFormat), string.Join(", ", result.Members.Select(member => $"{member.Name} {member.Level}"))).ConfigureAwait(false);
        }

        return result.Status is BotTeamStatus.PlayerIsNotPartyMaster or BotTeamStatus.PartyIsFull
               || result.Members.Count(bot => bot.RegularLeaderName == player.Name) >= count;
    }

    private sealed record Call(DateTime NextUtc, DateTime EndUtc);
}
