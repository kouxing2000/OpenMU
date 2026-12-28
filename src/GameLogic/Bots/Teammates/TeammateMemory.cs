// <copyright file="TeammateMemory.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots.Teammates;

using MUnique.OpenMU.Persistence.Teammates;

/// <summary>
/// The memory of a teammate. It never forgets anything, but it can only have a part of it in mind at once: its notes,
/// the latest lines, and older ones which have to do with the current topic.
/// </summary>
internal sealed class TeammateMemory
{
    private const int MinimumWordLength = 3;

    private readonly object _syncRoot = new();
    private readonly List<TeammateMemoryEntry> _notes = [];
    private readonly List<TeammateMemoryEntry> _lines = [];
    private readonly Dictionary<Guid, TeammateProfile> _profiles;

    /// <summary>
    /// Initializes a new instance of the <see cref="TeammateMemory"/> class.
    /// </summary>
    /// <param name="entries">The stored entries, the oldest first.</param>
    /// <param name="profiles">The profiles to which they belong: the characters of one person.</param>
    public TeammateMemory(IEnumerable<TeammateMemoryEntry> entries, IReadOnlyCollection<TeammateProfile> profiles)
    {
        this._profiles = profiles.ToDictionary(profile => profile.Id);
        foreach (var entry in entries)
        {
            this.Add(entry);
        }
    }

    /// <summary>
    /// Gets the number of things it remembers.
    /// </summary>
    public int Count
    {
        get
        {
            lock (this._syncRoot)
            {
                return this._notes.Count + this._lines.Count;
            }
        }
    }

    /// <summary>
    /// Adds an entry.
    /// </summary>
    /// <param name="entry">The entry.</param>
    public void Add(TeammateMemoryEntry entry)
    {
        lock (this._syncRoot)
        {
            (entry.Kind == TeammateMemoryKind.Note ? this._notes : this._lines).Add(entry);
        }
    }

    /// <summary>
    /// Determines whether there is already a note or, since the given time, an event with the text.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="since">The time (UTC).</param>
    /// <returns><c>true</c>, if there is one.</returns>
    public bool Contains(string text, DateTime since)
    {
        lock (this._syncRoot)
        {
            return this._notes.Any(note => note.Text == text)
                   || Enumerable.Reverse(this._lines).TakeWhile(line => line.At >= since).Any(line => line.Kind == TeammateMemoryKind.Event && line.Text == text);
        }
    }

    /// <summary>
    /// Gets what the teammate has in mind.
    /// </summary>
    /// <param name="topic">The text of the occasion.</param>
    /// <param name="profileId">The identifier of the profile with the current characters of the two.</param>
    /// <param name="notes">The highest number of notes.</param>
    /// <param name="recent">The number of latest lines.</param>
    /// <param name="related">The highest number of older lines about the topic.</param>
    /// <returns>The part of the memory.</returns>
    public TeammateRecollection Recall(string topic, Guid profileId, int notes, int recent, int related)
    {
        lock (this._syncRoot)
        {
            var olderCount = Math.Max(0, this._lines.Count - recent);
            return new TeammateRecollection
            {
                FriendsSince = this._profiles.Values.Select(profile => profile.AdoptedAt).DefaultIfEmpty().Min(),
                LastContact = this._lines.LastOrDefault(line => line.Text != topic)?.At,
                Notes = this._notes.TakeLast(notes).Select(note => note.Text).ToList(),
                Related = this.FindRelated(topic, olderCount, related).Select(entry => this.ToLine(entry, profileId)).ToList(),
                Recent = this._lines.Skip(olderCount).Select(entry => this.ToLine(entry, profileId)).ToList(),
            };
        }
    }

    /// <summary>
    /// Gets the terms by which the memory is searched: the words, and the pairs of characters of a language like Chinese,
    /// which doesn't separate its words.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns>The terms in lower case.</returns>
    internal static HashSet<string> GetTerms(string text)
    {
        var terms = new HashSet<string>(StringComparer.Ordinal);
        var lower = text.ToLowerInvariant();
        for (var start = 0; start < lower.Length;)
        {
            if (!char.IsLetterOrDigit(lower[start]))
            {
                start++;
                continue;
            }

            var isIdeographic = IsIdeographic(lower[start]);
            var end = start + 1;
            while (end < lower.Length && char.IsLetterOrDigit(lower[end]) && IsIdeographic(lower[end]) == isIdeographic)
            {
                end++;
            }

            if (!isIdeographic && end - start >= MinimumWordLength)
            {
                terms.Add(lower[start..end]);
            }

            for (var i = start; isIdeographic && i + 1 < end; i++)
            {
                terms.Add(lower.Substring(i, 2));
            }

            start = end;
        }

        return terms;
    }

    private static bool IsIdeographic(char character) => character >= '\u2E80';

    /// <summary>
    /// Creates the line. It names the characters which the two played, if they were others than now.
    /// </summary>
    private TeammateMemoryLine ToLine(TeammateMemoryEntry entry, Guid profileId)
    {
        var who = entry.Kind switch
        {
            TeammateMemoryKind.FriendSaid => "friend",
            TeammateMemoryKind.TeammateSaid => "me",
            _ => "event",
        };
        var past = this._profiles.GetValueOrDefault(entry.ProfileId);
        var current = this._profiles.GetValueOrDefault(profileId);
        return new TeammateMemoryLine(
            entry.At,
            who,
            entry.Text,
            past?.TeammateId == current?.TeammateId ? null : past?.TeammateName,
            past?.FriendId == current?.FriendId ? null : past?.FriendName);
    }

    /// <summary>
    /// Finds the lines which share the most telling terms with the topic: a term which is in nearly every line says little.
    /// </summary>
    private IEnumerable<TeammateMemoryEntry> FindRelated(string topic, int count, int maximum)
    {
        var terms = GetTerms(topic);
        if (terms.Count == 0 || count == 0)
        {
            return [];
        }

        var matches = this._lines
            .Take(count)
            .Select(line => (Line: line, Terms: terms.Where(term => line.Text.Contains(term, StringComparison.OrdinalIgnoreCase)).ToList()))
            .Where(match => match.Terms.Count > 0)
            .ToList();
        var weights = matches
            .SelectMany(match => match.Terms)
            .GroupBy(term => term)
            .ToDictionary(term => term.Key, term => Math.Log(1 + ((double)count / term.Count())));
        return matches
            .OrderByDescending(match => match.Terms.Sum(term => weights[term]))
            .ThenByDescending(match => match.Line.At)
            .Take(maximum)
            .Select(match => match.Line)
            .OrderBy(line => line.At);
    }
}
