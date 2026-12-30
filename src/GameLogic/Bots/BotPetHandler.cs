// <copyright file="BotPetHandler.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

using MUnique.OpenMU.DataModel.Configuration.Items;
using MUnique.OpenMU.GameLogic.Attributes;
using MUnique.OpenMU.GameLogic.Offline;

/// <summary>
/// Decides which pet a bot buys: a fighter wants the damage of an Imp, and an elf who supports the others wants to survive
/// with a Guardian Angel.
/// </summary>
/// <remarks>
/// Mounts are left out, because a character can't use all of its skills while it rides, and has to dismount for some events.
/// The pets which do more, like the Demon, the Spirit of Guardian, the Pet Skeleton or the Pet Unicorn, are left to the players,
/// so that they stay something special.
/// </remarks>
internal static class BotPetHandler
{
    /// <summary>
    /// A pet with less than this share of its durability would hardly last until the next visit in town. The bots don't repair pets.
    /// </summary>
    private const double WornOutShare = 0.25;

    /// <summary>
    /// Determines whether the bot has no pet, or one which is almost used up. It never gives up a mount.
    /// </summary>
    /// <param name="bot">The bot.</param>
    /// <returns><c>true</c>, if it should buy one.</returns>
    public static bool NeedsPet(OfflinePlayer bot)
        => bot.StowedMount is null
           && (bot.Inventory?.GetItem(InventoryConstants.PetSlot) is not { Definition: { } definition } pet
               || (!IsMount(definition) && pet.Durability < definition.Durability * WornOutShare));

    /// <summary>
    /// Determines whether the item is a pet which helps the bot.
    /// </summary>
    /// <param name="bot">The bot.</param>
    /// <param name="definition">The definition of the item.</param>
    /// <returns><c>true</c>, if the bot would buy it.</returns>
    public static bool IsSuitable(OfflinePlayer bot, ItemDefinition definition)
        => new ItemIdentifier(definition.Number, definition.Group) == (BotBuild.IsSupportElf(bot) ? ItemConstants.Angel : ItemConstants.Imp);

    private static bool IsMount(ItemDefinition definition)
        => definition.BasePowerUpAttributes.Any(powerUp => powerUp.TargetAttribute == Stats.MovementSpeed);
}
