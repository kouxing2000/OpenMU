// <copyright file="BotBuild.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

using MUnique.OpenMU.DataModel.Configuration;

/// <summary>
/// Single place for bot build variants.
/// </summary>
/// <remarks>
/// Variant 1 of the elf is the energy buffer.
/// </remarks>
internal static class BotBuild
{
    private const int SupportElfVariant = 1;

    private const int EnergyGladiatorVariant = 1;

    /// <summary>The index of the supporter's build which spends nearly all points for energy, see <see cref="BotProgression.GetBuilds"/>.</summary>
    private const int PureSupporterBuild = 2;

    /// <summary>
    /// Gets the stable build variant for a character name.
    /// </summary>
    /// <param name="characterName">The character name.</param>
    internal static int GetVariant(string characterName)
    {
        return BotChoices.Get(characterName).BuildKind ?? (characterName.Aggregate(0, (acc, c) => acc + c) % 2);
    }

    /// <summary>
    /// Gets the variant a generated character name should hit.
    /// </summary>
    /// <param name="wantSupport">Whether the buffer build is wanted.</param>
    internal static int WantedVariant(bool wantSupport)
    {
        return wantSupport ? SupportElfVariant : 0;
    }

    /// <summary>
    /// Checks for an elf class in any generation.
    /// </summary>
    /// <param name="characterClass">The character class.</param>
    internal static bool IsElf(CharacterClass characterClass)
    {
        return characterClass.Number is BotClassNumbers.FairyElfNumber or BotClassNumbers.MuseElfNumber or BotClassNumbers.HighElfNumber;
    }

    /// <summary>
    /// Checks whether the characters of a class are women. The class decides about it: only the elves and the summoners are.
    /// </summary>
    /// <param name="characterClass">The character class.</param>
    internal static bool IsFemale(CharacterClass characterClass)
    {
        return GetLine(characterClass) is BotClassNumbers.FairyElfNumber or BotClassNumbers.SummonerNumber;
    }

    /// <summary>
    /// Checks for the energy elf buffer build.
    /// </summary>
    /// <param name="characterClass">The character class.</param>
    /// <param name="characterName">The character name.</param>
    internal static bool IsSupportElf(CharacterClass? characterClass, string? characterName)
    {
        return characterClass is not null
            && characterName is not null
            && IsElf(characterClass)
            && GetVariant(characterName) == SupportElfVariant;
    }

    /// <summary>
    /// Checks for the energy elf buffer build of a player.
    /// </summary>
    /// <param name="player">The player.</param>
    internal static bool IsSupportElf(Player player)
    {
        return IsSupportElf(player.SelectedCharacter?.CharacterClass, player.Name);
    }

    /// <summary>
    /// Checks for the supporter elf who spends nearly all of her points for energy. She is there for the blessings and
    /// the health of the others, wears one of the light sets, and only shoots at what comes close.
    /// </summary>
    /// <param name="characterClass">The character class.</param>
    /// <param name="characterName">The character name.</param>
    internal static bool IsPureSupporter(CharacterClass? characterClass, string? characterName)
    {
        return IsSupportElf(characterClass, characterName)
            && BotStyle.GetBuildIndex(characterName!, BotProgression.GetBuilds(characterClass!, SupportElfVariant).Length) == PureSupporterBuild;
    }

    /// <summary>
    /// Checks for the supporter elf who spends nearly all of her points for energy.
    /// </summary>
    /// <param name="player">The player.</param>
    internal static bool IsPureSupporter(Player player)
    {
        return IsPureSupporter(player.SelectedCharacter?.CharacterClass, player.Name);
    }

    /// <summary>
    /// Gets the build key of a bot. One entry per party at most.
    /// </summary>
    /// <param name="characterClass">The character class.</param>
    /// <param name="characterName">The character name.</param>
    internal static (byte Line, int Slot) GetBuildKey(CharacterClass? characterClass, string? characterName)
    {
        if (characterClass is null || characterName is null)
        {
            return (byte.MaxValue, 0);
        }

        return (GetLine(characterClass), GetVariant(characterName));
    }

    /// <summary>
    /// Gets the number of the first generation of a class, which is the same for all of its generations.
    /// </summary>
    /// <param name="characterClass">The character class.</param>
    internal static byte GetLine(CharacterClass characterClass)
    {
        return characterClass.Number switch
        {
            BotClassNumbers.DarkKnightNumber or BotClassNumbers.BladeKnightNumber or BotClassNumbers.BladeMasterNumber => BotClassNumbers.DarkKnightNumber,
            BotClassNumbers.FairyElfNumber or BotClassNumbers.MuseElfNumber or BotClassNumbers.HighElfNumber => BotClassNumbers.FairyElfNumber,
            BotClassNumbers.MagicGladiatorNumber or BotClassNumbers.DuelMasterNumber => BotClassNumbers.MagicGladiatorNumber,
            BotClassNumbers.DarkWizardNumber or BotClassNumbers.SoulMasterNumber or BotClassNumbers.GrandMasterNumber => BotClassNumbers.DarkWizardNumber,
            BotClassNumbers.DarkLordNumber or BotClassNumbers.LordEmperorNumber => BotClassNumbers.DarkLordNumber,
            BotClassNumbers.SummonerNumber or BotClassNumbers.BloodySummonerNumber or BotClassNumbers.DimensionMasterNumber => BotClassNumbers.SummonerNumber,
            BotClassNumbers.RageFighterNumber or BotClassNumbers.FistMasterNumber => BotClassNumbers.RageFighterNumber,
            _ => characterClass.Number,
        };
    }

    /// <summary>
    /// Gets what a build is in a team, usually its class. An elf who heals and one who shoots have nothing in common.
    /// A Magic Gladiator who spends its points for energy casts spells with a staff, so a player takes it for another wizard.
    /// </summary>
    /// <param name="build">The build key.</param>
    internal static (byte Line, int Slot) GetRole((byte Line, int Slot) build)
        => build switch
        {
            { Line: BotClassNumbers.FairyElfNumber, Slot: SupportElfVariant } => build,
            { Line: BotClassNumbers.MagicGladiatorNumber, Slot: EnergyGladiatorVariant } => (BotClassNumbers.DarkWizardNumber, 0),
            _ => (build.Line, 0),
        };

    /// <summary>
    /// Gets the build key of a player.
    /// </summary>
    /// <param name="player">The player.</param>
    internal static (byte Line, int Slot) GetBuildKey(Player player)
    {
        return GetBuildKey(player.SelectedCharacter?.CharacterClass, player.Name);
    }
}
