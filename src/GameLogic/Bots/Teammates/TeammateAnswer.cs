// <copyright file="TeammateAnswer.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots.Teammates;

using System.Text.Json;

/// <summary>
/// The answer of a brain. Everything is optional.
/// </summary>
/// <remarks>
/// A language model doesn't always stick to the format, so the parser forgives what it can. Nothing of the answer is
/// trusted: the game cleans the text, and it only accepts options which it offered.
/// </remarks>
public sealed record TeammateAnswer
{
    private const int MaximumNotes = 3;

    private const int MaximumNoteLength = 200;

    private static readonly JsonDocumentOptions Tolerant = new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip };

    /// <summary>
    /// Gets what the teammate says. If it's empty, it says nothing.
    /// </summary>
    public string? Say { get; init; }

    /// <summary>
    /// Gets the gesture which it makes, see <see cref="TeammateLimits.Gestures"/>.
    /// </summary>
    public string? Gesture { get; init; }

    /// <summary>
    /// Gets what it wants to remember forever.
    /// </summary>
    public IReadOnlyList<string> Remember { get; init; } = [];

    /// <summary>
    /// Gets what it decided: the identifiers of the options by the name of the decision.
    /// </summary>
    public IReadOnlyDictionary<string, string> Choose { get; init; } = new Dictionary<string, string>();

    /// <summary>
    /// Parses the text of a brain: a JSON object, which may be surrounded by other text, or just what the teammate says.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns>The answer.</returns>
    /// <exception cref="JsonException">The text looks like an answer in JSON, but it isn't valid.</exception>
    public static TeammateAnswer Parse(string text)
    {
        var start = text.IndexOf('{', StringComparison.Ordinal);
        if (start < 0)
        {
            return new TeammateAnswer { Say = text.Trim() };
        }

        var end = text.LastIndexOf('}');
        using var document = JsonDocument.Parse(text.AsMemory(start, Math.Max(end - start + 1, 1)), Tolerant);
        var root = document.RootElement;
        return new TeammateAnswer
        {
            Say = GetString(root, "say"),
            Gesture = GetString(root, "gesture"),
            Remember = GetNotes(root).Take(MaximumNotes).ToList(),
            Choose = GetChoices(root),
        };
    }

    private static string? GetString(JsonElement parent, string name)
        => parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()?.Trim() : null;

    private static IEnumerable<string> GetNotes(JsonElement root)
    {
        if (!root.TryGetProperty("remember", out var notes))
        {
            return [];
        }

        var elements = notes.ValueKind == JsonValueKind.Array ? notes.EnumerateArray().ToList() : [notes];
        return elements
            .Where(note => note.ValueKind == JsonValueKind.String)
            .Select(note => note.GetString()!.Trim())
            .Where(note => note.Length > 0)
            .Select(note => note.Length > MaximumNoteLength ? note[..MaximumNoteLength] : note);
    }

    private static Dictionary<string, string> GetChoices(JsonElement root)
        => root.TryGetProperty("choose", out var choices) && choices.ValueKind == JsonValueKind.Object
            ? choices.EnumerateObject()
                .Where(choice => choice.Value.ValueKind == JsonValueKind.String)
                .GroupBy(choice => choice.Name)
                .ToDictionary(choice => choice.Key, choice => choice.Last().Value.GetString()!)
            : [];
}
