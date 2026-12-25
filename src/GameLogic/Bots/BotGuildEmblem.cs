// <copyright file="BotGuildEmblem.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots;

/// <summary>
/// Draws the emblems of the bot guilds.
/// </summary>
internal static class BotGuildEmblem
{
    /// <summary>
    /// The number of pixels in each direction.
    /// </summary>
    private const int Size = 8;

    /// <summary>
    /// The number of the colors of the client's palette; the first one is transparent.
    /// </summary>
    private const int ColorCount = 16;

    /// <summary>
    /// Creates the emblem of a guild: a symmetric pattern in two colors which follows from the name, so
    /// the same guild always gets the same one.
    /// </summary>
    /// <param name="guildName">The name of the guild.</param>
    /// <returns>The emblem with 8 x 8 pixels, 4 bits each.</returns>
    public static byte[] Create(string guildName)
    {
        // Not string.GetHashCode, because it differs with every start of the server.
        var seed = 2166136261u;
        foreach (var character in guildName)
        {
            seed = (seed ^ character) * 16777619u;
        }

        var random = new Random((int)(seed & int.MaxValue));
        var mainColor = random.Next(1, ColorCount);
        var secondColor = 1 + ((mainColor + random.Next(1, ColorCount - 1) - 1) % (ColorCount - 1));
        var emblem = new byte[Size * Size / 2];
        for (var y = 0; y < Size; y++)
        {
            for (var x = 0; x < Size / 2; x++)
            {
                var color = random.Next(5) switch
                {
                    0 or 1 => mainColor,
                    2 or 3 => secondColor,
                    _ => 0,
                };
                SetPixel(emblem, x, y, color);
                SetPixel(emblem, Size - 1 - x, y, color);
            }
        }

        return emblem;
    }

    private static void SetPixel(byte[] emblem, int x, int y, int color)
    {
        var index = ((y * Size) + x) / 2;
        emblem[index] |= (byte)(x % 2 == 0 ? color << 4 : color);
    }
}
