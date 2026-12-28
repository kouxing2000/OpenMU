// <copyright file="TeammateSpeech.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots.Teammates;

using System.Globalization;
using System.Text;
using MUnique.OpenMU.GameLogic.Offline;
using MUnique.OpenMU.GameLogic.Views;
using MUnique.OpenMU.Interfaces;

/// <summary>
/// Says the text of a language model like a player would: in short lines, one after the other.
/// </summary>
internal static class TeammateSpeech
{
    /// <summary>
    /// The highest number of lines per answer.
    /// </summary>
    internal const int MaximumLines = 3;

    /// <summary>
    /// The highest number of bytes of a line. The game client has room for 90 characters, but it checks the number of bytes,
    /// and a prefix selects the party chat.
    /// </summary>
    internal const int MaximumLineBytes = 85;

    /// <summary>
    /// The characters with which the game client recognizes the kind of a message, and the commands.
    /// </summary>
    private const string Prefixes = "~@#$/ ";

    private const string LineEnds = "，。！？；、,.!?; ";

    private static readonly TimeSpan TimePerCharacter = TimeSpan.FromMilliseconds(60);

    private static readonly IReadOnlyDictionary<string, Func<CultureInfo, string>> NoValues = new Dictionary<string, Func<CultureInfo, string>>();

    /// <summary>
    /// Says the text.
    /// </summary>
    /// <param name="teammate">The teammate.</param>
    /// <param name="friend">The player.</param>
    /// <param name="lines">The lines, see <see cref="GetLines"/>.</param>
    /// <param name="channel">The chat in which it answers; <c>null</c> for the party.</param>
    /// <param name="gesture">The gesture.</param>
    public static async ValueTask SayAsync(OfflinePlayer teammate, Player friend, IReadOnlyList<string> lines, ChatMessageType? channel, BotChatGesture gesture)
    {
        for (var i = 0; i < lines.Count; i++)
        {
            if (i > 0)
            {
                await Task.Delay(TimePerCharacter * lines[i].Length).ConfigureAwait(false);
            }

            var text = new LocalizedString(lines[i]);
            var lineGesture = i == 0 ? gesture : BotChatGesture.None;
            if (channel == ChatMessageType.Whisper)
            {
                await BotChatSpeaker.WhisperAsync(teammate, friend, text, NoValues, gesture: lineGesture).ConfigureAwait(false);
            }
            else if (channel != ChatMessageType.Normal && teammate.Party is { } party && ReferenceEquals(friend.Party, party))
            {
                await BotChatSpeaker.PartySayAsync(teammate, party, text, NoValues, gesture: lineGesture, toward: friend).ConfigureAwait(false);
            }
            else
            {
                await BotChatSpeaker.SayAsync(teammate, text, NoValues, gesture: lineGesture, toward: friend).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Cleans the text, and splits it into lines which the game client can show.
    /// </summary>
    /// <param name="text">The text of the language model.</param>
    /// <returns>The lines, without what doesn't fit.</returns>
    public static IReadOnlyList<string> GetLines(string? text)
    {
        var rest = Clean(text ?? string.Empty);
        var lines = new List<string>();
        while (rest.Length > 0 && lines.Count < MaximumLines)
        {
            var length = GetLineLength(rest);
            if (rest[..length].Trim() is { Length: > 0 } line)
            {
                lines.Add(line);
            }

            rest = rest[length..].TrimStart(Prefixes.ToCharArray());
        }

        return lines;
    }

    private static string Clean(string text)
    {
        var result = new StringBuilder(text.Length);
        foreach (var rune in text.EnumerateRunes())
        {
            if (Rune.IsControl(rune) || Rune.IsWhiteSpace(rune))
            {
                result.Append(' ');
            }
            else if (rune.IsBmp)
            {
                // The font of the game client has no emojis.
                result.Append(rune.ToString());
            }
        }

        // Two of them separate the languages of a text, see LocalizedString.
        return string.Join(' ', result.Replace("||", " ").ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries)).TrimStart(Prefixes.ToCharArray());
    }

    private static int GetLineLength(string text)
    {
        var length = 0;
        for (var bytes = 0; length < text.Length; length++)
        {
            bytes += Encoding.UTF8.GetByteCount(text.AsSpan(length, 1));
            if (bytes > MaximumLineBytes)
            {
                break;
            }
        }

        if (length == text.Length)
        {
            return length;
        }

        // The end of a phrase looks better than a full line, unless the line would get very short.
        var end = text.LastIndexOfAny(LineEnds.ToCharArray(), length - 1);
        return end >= length / 2 ? end + 1 : length;
    }
}
