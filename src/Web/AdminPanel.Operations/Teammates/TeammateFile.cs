// <copyright file="TeammateFile.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Web.AdminPanel.Operations.Teammates;

using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using MUnique.OpenMU.Persistence.Teammates;

/// <summary>A friend with everything it remembers, as it's written into a file.</summary>
/// <remarks>
/// The file doesn't depend on the identifiers of one database: on another computer, the characters are found by their names.
/// </remarks>
internal sealed record TeammateFile
{
    /// <summary>Tells that a file contains a friend.</summary>
    public const string FormatName = "openmu-ai-friend";

    /// <summary>The current version of the format.</summary>
    public const int CurrentVersion = 1;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, false) },
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
    };

    /// <summary>Gets the name of the format.</summary>
    public required string Format { get; init; }

    /// <summary>Gets the version of the format.</summary>
    public required int Version { get; init; }

    /// <summary>Gets the time (UTC) at which the file was written.</summary>
    public DateTime ExportedAt { get; init; }

    /// <summary>Gets the name of the old friend; empty, if it's just a bot.</summary>
    public string OldFriendName { get; init; } = string.Empty;

    /// <summary>Gets what the player wrote about the old friend.</summary>
    public string Background { get; init; } = string.Empty;

    /// <summary>Gets the characters with which the two met each other, the latest first.</summary>
    public required IReadOnlyList<PlayedCharacters> Characters { get; init; }

    /// <summary>Gets everything the friend remembers, the oldest first.</summary>
    public required IReadOnlyList<Memory> Memories { get; init; }

    /// <summary>Gets the name of the friend.</summary>
    [JsonIgnore]
    public string Name => this.OldFriendName.Length > 0 ? this.OldFriendName : this.Characters[0].TeammateName;

    /// <summary>Gets the name of the file.</summary>
    [JsonIgnore]
    public string FileName => $"ai-friend-{string.Concat(this.Name.Split(Path.GetInvalidFileNameChars()))}-{this.ExportedAt.ToLocalTime():yyyyMMdd-HHmmss}.json";

    /// <summary>Creates the content of a file.</summary>
    /// <param name="profiles">The profiles of the friend, the latest first.</param>
    /// <param name="memory">Everything the friend remembers.</param>
    /// <param name="now">The current time (UTC).</param>
    /// <returns>The file.</returns>
    public static TeammateFile Create(IReadOnlyList<TeammateProfile> profiles, IEnumerable<TeammateMemoryEntry> memory, DateTime now)
    {
        var indexes = profiles.Index().ToDictionary(profile => profile.Item.Id, profile => profile.Index);
        return new TeammateFile
        {
            Format = FormatName,
            Version = CurrentVersion,
            ExportedAt = now,
            OldFriendName = profiles[0].OldFriendName,
            Background = profiles[0].Background,
            Characters = profiles.Select(profile => new PlayedCharacters(
                profile.TeammateName,
                profile.TeammateId,
                profile.FriendName,
                profile.AdoptedAt,
                profile.LastAdoptedAt,
                profile.IsActive,
                ParseChoices(profile.Choices))).ToList(),
            Memories = memory.Select(entry => new Memory(indexes[entry.ProfileId], entry.At, entry.Kind, entry.Text)).ToList(),
        };
    }

    /// <summary>Reads the content of a file.</summary>
    /// <param name="content">The content.</param>
    /// <returns>The file, or the reason why it can't be read.</returns>
    public static (TeammateFile? File, TeammateImportStatus Status) Read(string content)
    {
        try
        {
            // The rest of a newer file could look completely different.
            if (JsonNode.Parse(content) is not JsonObject json || json["format"]?.GetValue<string>() != FormatName)
            {
                return (null, TeammateImportStatus.InvalidFile);
            }

            if (json["version"]?.GetValue<int>() > CurrentVersion)
            {
                return (null, TeammateImportStatus.NewerVersion);
            }

            var file = json.Deserialize<TeammateFile>(Json)!;
            var isValid = file.Characters.Count > 0
                          && file.Characters.All(characters => characters is { TeammateName.Length: > 0 })
                          && file.Memories.All(memory => memory is not null && memory.Character >= 0 && memory.Character < file.Characters.Count && Enum.IsDefined(memory.Kind));
            return isValid ? (file, TeammateImportStatus.Ok) : (null, TeammateImportStatus.InvalidFile);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
        {
            return (null, TeammateImportStatus.InvalidFile);
        }
    }

    /// <summary>Gets the text of the file.</summary>
    /// <returns>The text.</returns>
    public string Write() => JsonSerializer.Serialize(this, Json);

    private static JsonObject ParseChoices(string choices)
    {
        try
        {
            return JsonNode.Parse(choices) as JsonObject ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>The characters which the two played.</summary>
    /// <param name="TeammateName">The name of the bot.</param>
    /// <param name="TeammateId">The identifier of the bot, which only means something in the same database.</param>
    /// <param name="FriendName">The name of the character of the player.</param>
    /// <param name="AdoptedAt">The time (UTC) at which they became friends.</param>
    /// <param name="LastAdoptedAt">The time (UTC) at which the player chose the bot the last time.</param>
    /// <param name="IsActive">Whether the bot was this friend when the file was written.</param>
    /// <param name="Choices">What the bot decided because of their talks.</param>
    internal sealed record PlayedCharacters(
        string TeammateName,
        Guid TeammateId,
        string FriendName,
        DateTime AdoptedAt,
        DateTime LastAdoptedAt,
        bool IsActive,
        JsonObject Choices);

    /// <summary>Something the friend remembers.</summary>
    /// <param name="Character">The index of the <see cref="Characters"/> which the two played at that time.</param>
    /// <param name="At">The time (UTC).</param>
    /// <param name="Kind">The kind.</param>
    /// <param name="Text">The text.</param>
    internal sealed record Memory(int Character, DateTime At, TeammateMemoryKind Kind, string Text);
}
