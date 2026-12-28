// <copyright file="TeammateMind.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Bots.Teammates;

using System.Globalization;
using System.Text.Json;
using System.Threading;
using Microsoft.Extensions.Logging;
using MUnique.OpenMU.GameLogic.Offline;
using MUnique.OpenMU.GameLogic.Views;
using MUnique.OpenMU.Persistence.Teammates;

/// <summary>
/// The mind of one teammate: it remembers, thinks about one thing after the other with the help of its brain, and does
/// what comes to it.
/// </summary>
internal sealed class TeammateMind
{
    private const int MilestoneLevels = 50;

    /// <summary>
    /// The number of times in a row in which it starts a conversation, before the player says something again.
    /// </summary>
    private const int MaximumUnansweredOpenings = 2;

    /// <summary>
    /// The time to read a line. If the player writes several lines, there is only one answer to them.
    /// </summary>
    private static readonly TimeSpan ReadingTime = TimeSpan.FromSeconds(1);

    /// <summary>
    /// The time in which the same event isn't worth to be remembered again.
    /// </summary>
    private static readonly TimeSpan SameEventTime = TimeSpan.FromMinutes(10);

    private readonly ITeammateRepository _repository;
    private readonly TeammateMemories _memories;
    private readonly object _syncRoot = new();
    private Thought? _next;
    private bool _isThinking;
    private DateTime _lastTalkUtc = DateTime.UtcNow;
    private DateTime _nextRemarkUtc;
    private int _unansweredOpenings;
    private bool _isDeleted;

    /// <summary>
    /// Initializes a new instance of the <see cref="TeammateMind"/> class.
    /// </summary>
    /// <param name="profile">The profile.</param>
    /// <param name="repository">The repository of the profile and the memory.</param>
    /// <param name="memories">The memories of all teammates.</param>
    public TeammateMind(TeammateProfile profile, ITeammateRepository repository, TeammateMemories memories)
    {
        this.Profile = profile;
        this._repository = repository;
        this._memories = memories;
    }

    /// <summary>
    /// Gets the profile.
    /// </summary>
    public TeammateProfile Profile { get; }

    /// <summary>
    /// Reads the choices of a profile.
    /// </summary>
    /// <param name="profile">The profile.</param>
    /// <returns>The choices; <c>null</c>, if they can't be read.</returns>
    public static BotChoices? ReadChoices(TeammateProfile profile)
    {
        try
        {
            return JsonSerializer.Deserialize<BotChoices>(profile.Choices);
        }
        catch (JsonException)
        {
            // It could have been imported from a file which somebody edited. All the other teammates should still be there.
            return null;
        }
    }

    /// <summary>
    /// Converts choices into the text which is stored in the profile.
    /// </summary>
    /// <param name="choices">The choices.</param>
    /// <returns>The text.</returns>
    public static string WriteChoices(BotChoices choices) => JsonSerializer.Serialize(choices);

    /// <summary>
    /// Gets everything it remembers.
    /// </summary>
    /// <returns>The memory.</returns>
    public ValueTask<TeammateMemory> GetMemoryAsync() => this._memories.GetAsync(this.Profile);

    /// <summary>
    /// Remembers an event.
    /// </summary>
    /// <param name="text">What happened.</param>
    public ValueTask RememberEventAsync(string text) => this.RememberAsync(TeammateMemoryKind.Event, text);

    /// <summary>
    /// Makes it stop, because its profile and its memory were deleted.
    /// </summary>
    public void Delete()
    {
        lock (this._syncRoot)
        {
            this._isDeleted = true;
            this._next = null;
        }
    }

    /// <summary>
    /// Determines whether it's time to start a conversation.
    /// </summary>
    /// <param name="quietTime">The configured time.</param>
    /// <returns><c>true</c>, if nobody said anything for so long.</returns>
    public bool IsTooQuiet(TimeSpan quietTime)
        => quietTime > TimeSpan.Zero
           && this._unansweredOpenings < MaximumUnansweredOpenings
           && DateTime.UtcNow - this._lastTalkUtc > quietTime * (this._unansweredOpenings + 1);

    /// <summary>
    /// Handles something which the player said.
    /// </summary>
    /// <param name="talk">The two and the brain.</param>
    /// <param name="text">The text.</param>
    /// <param name="channel">The chat in which the player said it.</param>
    public async ValueTask HearAsync(TeammateTalk talk, string text, ChatMessageType channel)
    {
        this._unansweredOpenings = 0;
        this._lastTalkUtc = DateTime.UtcNow;
        await this.RememberAsync(TeammateMemoryKind.FriendSaid, text).ConfigureAwait(false);
        var channelName = channel switch
        {
            ChatMessageType.Whisper => "whisper",
            ChatMessageType.Party => "party",
            _ => "nearby",
        };
        this.Consider(new Thought(talk, new TeammateOccasion(TeammateOccasionKind.FriendSpoke, text, channelName, true), channel));
    }

    /// <summary>
    /// Handles something which happened. It isn't always worth a remark.
    /// </summary>
    /// <param name="talk">The two and the brain.</param>
    /// <param name="kind">The kind of event.</param>
    /// <param name="text">What happened.</param>
    /// <param name="isMemorable">If set to <c>true</c>, it remembers the event even if it says nothing about it.</param>
    public async ValueTask ExperienceAsync(TeammateTalk talk, string kind, string text, bool isMemorable)
    {
        var now = DateTime.UtcNow;
        if (isMemorable && !(await this.GetMemoryAsync().ConfigureAwait(false)).Contains(text, now - SameEventTime))
        {
            await this.RememberAsync(TeammateMemoryKind.Event, text).ConfigureAwait(false);
        }

        var isAnswerExpected = kind == TeammateOccasionKind.Adopted;
        if (!talk.IsBrainAvailable()
            || (!isAnswerExpected && (talk.Configuration.RemarkInterval <= TimeSpan.Zero || now < this._nextRemarkUtc)))
        {
            return;
        }

        this._nextRemarkUtc = now + talk.Configuration.RemarkInterval;
        if (kind == TeammateOccasionKind.Quiet)
        {
            this._unansweredOpenings++;
        }

        this.Consider(new Thought(talk, new TeammateOccasion(kind, text, IsAnswerExpected: isAnswerExpected), null));
    }

    /// <summary>
    /// Determines whether the level is one which it remembers.
    /// </summary>
    /// <param name="level">The level.</param>
    /// <returns><c>true</c>, if it is.</returns>
    internal static bool IsMilestone(int level) => level > 0 && level % MilestoneLevels == 0;

    /// <summary>
    /// Takes the thought as the next one. What the player says is more important than any event.
    /// </summary>
    private void Consider(Thought thought)
    {
        lock (this._syncRoot)
        {
            if (thought.Occasion.IsAnswerExpected || this._next is not { Occasion.IsAnswerExpected: true })
            {
                this._next = thought;
            }

            if (this._isThinking)
            {
                return;
            }

            this._isThinking = true;
        }

        _ = Task.Run(this.ThinkAsync);
    }

    private async Task ThinkAsync()
    {
        while (true)
        {
            await Task.Delay(ReadingTime).ConfigureAwait(false);
            Thought? thought;
            lock (this._syncRoot)
            {
                thought = this._next;
                this._next = null;
                if (thought is null)
                {
                    this._isThinking = false;
                    return;
                }
            }

            try
            {
                await this.ThinkAboutAsync(thought).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                thought.Talk.Teammate.Logger.LogError(ex, "The teammate '{Name}' couldn't finish its thought.", this.Profile.TeammateName);
            }
        }
    }

    private async ValueTask ThinkAboutAsync(Thought thought)
    {
        var (talk, occasion, channel) = thought;
        var (teammate, friend, configuration) = (talk.Teammate, talk.Friend, talk.Configuration);
        var memory = await this.GetMemoryAsync().ConfigureAwait(false);
        var recollection = memory.Recall(occasion.Text, this.Profile.Id, configuration.Notes, configuration.RecentLines, configuration.RelatedLines)
            with { Background = this.Profile.Background is { Length: > 0 } background ? background : null };
        var situation = TeammateFacts.Describe(occasion, teammate, friend, recollection);
        var instructions = TeammateTexts.GetInstructions(situation, configuration.Personality, friend.Culture);
        if (await talk.AskAsync(instructions, situation).ConfigureAwait(false) is not { } text || this._isDeleted)
        {
            return;
        }

        TeammateAnswer answer;
        try
        {
            answer = TeammateAnswer.Parse(text);
        }
        catch (JsonException ex)
        {
            teammate.Logger.LogWarning(ex, "The brain of '{Name}' answered in a wrong format: {Text}", this.Profile.TeammateName, text);
            return;
        }

        await this.DecideAsync(teammate, situation.Decisions, answer.Choose, friend.Culture).ConfigureAwait(false);
        foreach (var note in answer.Remember.Where(note => !memory.Contains(note, DateTime.MaxValue)))
        {
            await this.RememberAsync(TeammateMemoryKind.Note, note).ConfigureAwait(false);
        }

        var lines = TeammateSpeech.GetLines(answer.Say);
        if (lines.Count > 0)
        {
            this._lastTalkUtc = DateTime.UtcNow;
            await this.RememberAsync(TeammateMemoryKind.TeammateSaid, string.Join(' ', lines)).ConfigureAwait(false);
        }

        _ = Enum.TryParse<BotChatGesture>(answer.Gesture, true, out var gesture);
        if (lines.Count > 0)
        {
            await TeammateSpeech.SayAsync(teammate, friend, lines, channel, gesture).ConfigureAwait(false);
        }
        else
        {
            await BotChatSpeaker.GestureAsync(teammate, gesture, friend).ConfigureAwait(false);
        }
    }

    private async ValueTask DecideAsync(OfflinePlayer teammate, IReadOnlyList<TeammateDecision> decisions, IReadOnlyDictionary<string, string> answers, CultureInfo culture)
    {
        foreach (var (name, optionId) in answers)
        {
            if (decisions.FirstOrDefault(d => d.Name == name) is not { } decision
                || TeammateDecisions.Decide(BotChoices.Get(teammate.Name), decision, optionId) is not { } choices)
            {
                continue;
            }

            BotChoices.Set(teammate.Name, choices);
            this.Profile.Choices = WriteChoices(choices);
            await this._repository.SaveProfileAsync(this.Profile).ConfigureAwait(false);
            var option = decision.Options.First(o => o.Id == optionId);
            await this.RememberAsync(TeammateMemoryKind.Event, TeammateTexts.Get(nameof(PlugInResources.AiTeammate_Decided), culture, decision.Title, option.Text)).ConfigureAwait(false);
            teammate.Logger.LogInformation("The teammate '{Name}' decided: {Decision} = {Option}", teammate.Name, name, option.Text);
        }
    }

    private async ValueTask RememberAsync(TeammateMemoryKind kind, string text)
    {
        if (this._isDeleted)
        {
            return;
        }

        var entry = new TeammateMemoryEntry { ProfileId = this.Profile.Id, At = DateTime.UtcNow, Kind = kind, Text = text };
        (await this.GetMemoryAsync().ConfigureAwait(false)).Add(entry);
        await this._repository.AddMemoryAsync(entry).ConfigureAwait(false);
    }

    private sealed record Thought(TeammateTalk Talk, TeammateOccasion Occasion, ChatMessageType? Channel);
}
