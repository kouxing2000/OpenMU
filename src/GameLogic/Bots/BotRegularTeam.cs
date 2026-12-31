// <copyright file="BotRegularTeam.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

using MUnique.OpenMU.GameLogic.Offline;
using MUnique.OpenMU.GameLogic.Views.Messenger;

/// <summary>
/// The regular team of a character (see <see cref="BotConfiguration.RegularTeams"/>): the bots which came at its
/// first call are the ones which come first at the next calls, too, and they don't join the team of another character.
/// They are friends of the character, so the player sees them in the friend list, and gets somebody else after
/// deleting one of them there.
/// </summary>
internal static class BotRegularTeam
{
    /// <summary>
    /// Determines whether the characters have regular teams.
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    /// <returns><c>true</c>, if they have; otherwise, <c>false</c>.</returns>
    public static bool IsActive(IGameContext gameContext)
        => BotFeaturePlugIn.GetConfiguration(gameContext)?.RegularTeams == true;

    /// <summary>
    /// Finds the character to whose regular team a bot belongs.
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    /// <param name="botCharacterId">The identifier of the character of the bot.</param>
    /// <returns>The name of the character, or <c>null</c> if the bot belongs to nobody.</returns>
    public static async ValueTask<string?> FindLeaderNameAsync(IGameContext gameContext, Guid botCharacterId)
    {
        if (!IsActive(gameContext))
        {
            return null;
        }

        using var context = gameContext.PersistenceContextProvider.CreateNewFriendServerContext();
        var friends = await context.GetFriendsAsync(botCharacterId).ConfigureAwait(false);
        return friends.FirstOrDefault(friend => friend.Accepted)?.FriendName;
    }

    /// <summary>
    /// Adds bots to the regular team of the player, as long as there is room. The ones which already belong to
    /// somebody are left out. The new ones get the gear for their level.
    /// </summary>
    /// <param name="leader">The player who leads the team.</param>
    /// <param name="team">The bots which are in the team now.</param>
    /// <returns>The added bots.</returns>
    public static async ValueTask<IReadOnlyList<OfflinePlayer>> AddAsync(Player leader, IEnumerable<OfflinePlayer> team)
    {
        var added = new List<OfflinePlayer>();
        var candidates = team.Where(bot => bot.RegularLeaderName is null).ToList();
        if (candidates.Count == 0
            || !IsActive(leader.GameContext)
            || (leader.GameContext as IGameServerContext)?.FriendServer is not { } friendServer
            || leader.SelectedCharacter is not { } character)
        {
            return added;
        }

        try
        {
            var free = leader.GameContext.Configuration.MaximumPartySize - 1 - await CountAsync(leader.GameContext, character.Id).ConfigureAwait(false);
            foreach (var bot in candidates.Take(Math.Max(free, 0)))
            {
                if (await friendServer.FriendRequestAsync(character.Name, bot.Name).ConfigureAwait(false))
                {
                    await leader.InvokeViewPlugInAsync<IFriendAddedPlugIn>(p => p.FriendAddedAsync(bot.Name)).ConfigureAwait(false);
                }

                await friendServer.FriendResponseAsync(bot.Name, character.Name, true).ConfigureAwait(false);
                bot.RegularLeaderName = character.Name;
                bot.IsNewRegular = true;
                bot.PendingBotActions.Enqueue(async () => await BotOutfitter.SupplyAsync(bot).ConfigureAwait(false));
                added.Add(bot);
            }
        }
        catch (Exception ex)
        {
            // The team itself is complete. The missing ones are added at the next call.
            leader.Logger.LogError(ex, "Couldn't add bots to the regular team of '{Player}'.", character.Name);
        }

        return added;
    }

    /// <summary>
    /// Releases a bot from the regular team of the player, after it was deleted from the friend list.
    /// </summary>
    /// <param name="leader">The player.</param>
    /// <param name="friendName">The name of the deleted friend.</param>
    public static void Release(Player leader, string friendName)
    {
        if (leader.GameContext.GetPlayerByCharacterName(friendName) is OfflinePlayer bot
            && bot.RegularLeaderName == leader.Name)
        {
            bot.RegularLeaderName = null;
            bot.FormerRegularLeaderName = leader.Name;
        }

        BotPopulation.Get(leader.GameContext)?.Release(leader.Name, friendName);
    }

    /// <summary>
    /// Counts the bots of the regular team, also the ones which aren't in the game at the moment.
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    /// <param name="characterId">The identifier of the character who leads the team.</param>
    /// <returns>The number of bots.</returns>
    public static async ValueTask<int> CountAsync(IGameContext gameContext, Guid characterId)
    {
        using var friendContext = gameContext.PersistenceContextProvider.CreateNewFriendServerContext();
        var friends = (await friendContext.GetFriendNamesAsync(characterId).ConfigureAwait(false)).ToList();
        if (friends.Count == 0)
        {
            return 0;
        }

        using var playerContext = gameContext.PersistenceContextProvider.CreateNewPlayerContext(gameContext.Configuration);
        var humans = await playerContext.FindAccountCharactersAsync(friends, false).ConfigureAwait(false);
        return friends.Except(humans.Select(human => human.CharacterName).OfType<string>()).Count();
    }
}
