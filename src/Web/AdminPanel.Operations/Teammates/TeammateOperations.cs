// <copyright file="TeammateOperations.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Web.AdminPanel.Operations.Teammates;

using System.Threading;
using Microsoft.Extensions.Logging;
using MUnique.OpenMU.DataModel.Configuration;
using MUnique.OpenMU.GameLogic;
using MUnique.OpenMU.GameLogic.Bots.Teammates;
using MUnique.OpenMU.Interfaces;
using MUnique.OpenMU.Persistence;
using MUnique.OpenMU.Persistence.AdminAuth;
using MUnique.OpenMU.Persistence.Teammates;

/// <summary>Shows and manages the friends who talk with the help of a language model, and what they remember.</summary>
/// <param name="repository">The repository of the friends and their memory.</param>
/// <param name="persistence">The persistence provider.</param>
/// <param name="configurations">The configuration source.</param>
/// <param name="servers">The server registry.</param>
/// <param name="backups">The folder in which a friend is saved before it's deleted.</param>
/// <param name="executor">The audit executor.</param>
/// <param name="time">The clock.</param>
/// <param name="logger">The logger.</param>
/// <remarks>
/// The running game servers keep the friends in memory, so they are told about each change.
/// </remarks>
public sealed class TeammateOperations(
    ITeammateRepository repository,
    IPersistenceContextProvider persistence,
    IDataSource<GameConfiguration> configurations,
    IServerProvider servers,
    TeammateBackupFolder backups,
    AdminOperationExecutor executor,
    TimeProvider time,
    ILogger<TeammateOperations> logger)
{
    private const string PrivateReason = "What the player and the friend said to each other is private, so it's kept to a person in the admin panel.";

    private IEnumerable<AiTeammatePlugIn> PlugIns => servers.Servers
        .OfType<IGameServerContextProvider>()
        .Select(server => server.Context.FeaturePlugIns.GetPlugIn<AiTeammatePlugIn>())
        .OfType<AiTeammatePlugIn>();

    /// <summary>Gets all friends.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The friends; first the current teammates, then the ones who talked last.</returns>
    [AdminOperation(AdminRole.Administrator)]
    [NotExposedToAgents(PrivateReason)]
    public async ValueTask<IReadOnlyList<TeammateFriend>> GetFriendsAsync(CancellationToken cancellationToken)
    {
        await executor.RequireAsync(AdminRoles.Administrator, cancellationToken).ConfigureAwait(false);
        var profiles = await repository.GetProfilesAsync(cancellationToken).ConfigureAwait(false);
        var summaries = (await repository.GetMemorySummariesAsync(cancellationToken).ConfigureAwait(false)).ToDictionary(summary => summary.ProfileId);
        using var context = await this.CreateContextAsync(cancellationToken).ConfigureAwait(false);
        var loginNames = (await context.FindAccountCharactersAsync(profiles.Select(profile => profile.FriendName).Distinct().ToList(), false, cancellationToken).ConfigureAwait(false))
            .GroupBy(character => character.AccountId)
            .ToDictionary(account => account.Key, account => account.First().LoginName);
        return profiles
            .GroupBy(profile => profile.GetPersonKey())
            .Select(person => CreateFriend(OrderByLatest(person)))
            .OrderByDescending(friend => friend.IsActive)
            .ThenByDescending(friend => friend.LastTalkAt)
            .ToList();

        TeammateFriend CreateFriend(IReadOnlyList<TeammateProfile> person)
        {
            var memories = person.Select(profile => summaries.GetValueOrDefault(profile.Id)).OfType<TeammateMemorySummary>().ToList();
            var latest = person[0];
            return new TeammateFriend(
                latest.Id,
                GetName(latest),
                latest.OldFriendName.Length > 0,
                loginNames.GetValueOrDefault(latest.FriendAccountId),
                latest.Background,
                person.Min(profile => profile.AdoptedAt),
                memories.Max(memory => memory.LastTalkAt),
                memories.Sum(memory => memory.Count),
                person.Select(profile => new TeammateCharacters(profile.Id, profile.TeammateName, profile.FriendName, profile.IsActive, profile.LastAdoptedAt)).ToList());
        }
    }

    /// <summary>Gets a part of what a friend remembers.</summary>
    /// <param name="profileId">The identifier of the friend, or of any of its characters.</param>
    /// <param name="kind">The kind of entries; <c>null</c> gets all of them.</param>
    /// <param name="text">A text which the entries must contain, no matter in which case.</param>
    /// <param name="offset">The number of matching entries to skip.</param>
    /// <param name="limit">The maximum number of entries.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The entries, the latest first.</returns>
    [AdminOperation(AdminRole.Administrator)]
    [NotExposedToAgents(PrivateReason)]
    public async ValueTask<TeammateMemoryPage> GetMemoryAsync(Guid profileId, TeammateMemoryKind? kind, string text, int offset, int limit, CancellationToken cancellationToken)
    {
        await executor.RequireAsync(AdminRoles.Administrator, cancellationToken).ConfigureAwait(false);
        AdminReadResult.ValidatePage(offset, limit);
        var person = await this.GetPersonAsync(profileId, cancellationToken).ConfigureAwait(false);
        var entries = (await this.GetMemoryAsync(person, cancellationToken).ConfigureAwait(false))
            .Where(entry => (kind is null || entry.Kind == kind) && entry.Text.Contains(text.Trim(), StringComparison.CurrentCultureIgnoreCase))
            .Reverse()
            .ToList();
        return new TeammateMemoryPage(entries.Skip(offset).Take(limit).ToList(), entries.Count);
    }

    /// <summary>Checks if the program which thinks for the friends can be reached.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The state; <c>null</c>, if the plugin isn't active, or its game server runs in another process.</returns>
    [AdminOperation(AdminRole.Administrator)]
    [NotExposedToAgents(PrivateReason)]
    public async ValueTask<TeammateBrain?> GetBrainAsync(CancellationToken cancellationToken)
    {
        await executor.RequireAsync(AdminRoles.Administrator, cancellationToken).ConfigureAwait(false);
        if (this.PlugIns.FirstOrDefault() is not { } plugIn)
        {
            return null;
        }

        var address = Uri.TryCreate(plugIn.CurrentConfiguration.BrainAddress, UriKind.Absolute, out var uri)
            ? uri.GetComponents(UriComponents.SchemeAndServer | UriComponents.Path, UriFormat.UriEscaped)
            : string.Empty;
        return new TeammateBrain(address, await plugIn.CheckBrainAsync(logger).ConfigureAwait(false));
    }

    /// <summary>Makes the friend forget one thing.</summary>
    /// <param name="profileId">The identifier of the friend, or of any of its characters.</param>
    /// <param name="entryId">The identifier of the entry.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>true</c>, if the friend remembered it.</returns>
    [AdminOperation(AdminRole.Administrator, ReadOnly = false)]
    [NotExposedToAgents(PrivateReason)]
    public ValueTask<bool> DeleteMemoryAsync(Guid profileId, long entryId, CancellationToken cancellationToken)
        => executor.ExecuteAsync(
            AdminRoles.Administrator,
            "teammate_delete_memory",
            new { profileId, entryId },
            async _ =>
            {
                var person = await this.GetPersonAsync(profileId, cancellationToken).ConfigureAwait(false);
                if ((await this.GetMemoryAsync(person, cancellationToken).ConfigureAwait(false)).All(entry => entry.Id != entryId))
                {
                    return false;
                }

                var isDeleted = await repository.DeleteMemoryAsync(entryId, cancellationToken).ConfigureAwait(false);
                await this.ReloadAsync().ConfigureAwait(false);
                return isDeleted;
            },
            cancellationToken);

    /// <summary>Makes a bot an ordinary one again. The friend keeps its memory.</summary>
    /// <param name="profileId">The identifier of the characters.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>true</c>, if the bot was this friend.</returns>
    [AdminOperation(AdminRole.Administrator, ReadOnly = false)]
    [NotExposedToAgents(PrivateReason)]
    public ValueTask<bool> UnbindAsync(Guid profileId, CancellationToken cancellationToken)
        => executor.ExecuteAsync(
            AdminRoles.Administrator,
            "teammate_unbind",
            new { profileId },
            async _ =>
            {
                var profile = (await repository.GetProfilesAsync(cancellationToken).ConfigureAwait(false)).FirstOrDefault(profile => profile.Id == profileId);
                if (profile is not { IsActive: true })
                {
                    return false;
                }

                profile.IsActive = false;
                await repository.SaveProfileAsync(profile, cancellationToken).ConfigureAwait(false);
                await this.ReloadAsync().ConfigureAwait(false);
                return true;
            },
            cancellationToken);

    /// <summary>Deletes a friend with everything it remembers. Before, it's saved in a file.</summary>
    /// <param name="profileId">The identifier of the friend, or of any of its characters.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The path of the file, which can be imported again.</returns>
    [AdminOperation(AdminRole.Administrator, ReadOnly = false)]
    [NotExposedToAgents(PrivateReason)]
    public async ValueTask<string> DeleteAsync(Guid profileId, CancellationToken cancellationToken)
    {
        var path = string.Empty;
        await executor.ExecuteAsync(
            AdminRoles.Administrator,
            "teammate_delete",
            new { profileId },
            async _ =>
            {
                var person = await this.GetPersonAsync(profileId, cancellationToken).ConfigureAwait(false);
                var file = await this.CreateFileAsync(person, cancellationToken).ConfigureAwait(false);
                path = await backups.SaveAsync(file.FileName, file.Write(), cancellationToken).ConfigureAwait(false);
                await repository.DeleteProfilesAsync(person.Select(profile => profile.Id).ToList(), cancellationToken).ConfigureAwait(false);
                await this.ReloadAsync().ConfigureAwait(false);
                return new { characters = person.Count, memories = file.Memories.Count };
            },
            cancellationToken).ConfigureAwait(false);
        return path;
    }

    /// <summary>Gets a friend with everything it remembers as the content of a file.</summary>
    /// <param name="profileId">The identifier of the friend, or of any of its characters.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The name and the content of the file.</returns>
    [AdminOperation(AdminRole.Administrator)]
    [NotExposedToAgents(PrivateReason)]
    public async ValueTask<(string FileName, string Content)> ExportAsync(Guid profileId, CancellationToken cancellationToken)
    {
        await executor.RequireAsync(AdminRoles.Administrator, cancellationToken).ConfigureAwait(false);
        var file = await this.CreateFileAsync(await this.GetPersonAsync(profileId, cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
        return (file.FileName, file.Write());
    }

    /// <summary>Looks into a file, without importing it.</summary>
    /// <param name="content">The content of the file.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>What is in the file, and which player it probably belongs to.</returns>
    [AdminOperation(AdminRole.Administrator)]
    [NotExposedToAgents(PrivateReason)]
    public async ValueTask<TeammateImportPreview> PreviewImportAsync(string content, CancellationToken cancellationToken)
    {
        await executor.RequireAsync(AdminRoles.Administrator, cancellationToken).ConfigureAwait(false);
        var (file, status) = TeammateFile.Read(content);
        if (file is null)
        {
            return new TeammateImportPreview(status);
        }

        using var context = await this.CreateContextAsync(cancellationToken).ConfigureAwait(false);
        var friendNames = file.Characters.Select(characters => characters.FriendName).ToList();
        var loginName = (await context.FindAccountCharactersAsync(friendNames, false, cancellationToken).ConfigureAwait(false))
            .Where(character => friendNames.Contains(character.CharacterName!))
            .GroupBy(character => character.LoginName)
            .MaxBy(account => account.Count())?.Key;
        return new TeammateImportPreview(
            status,
            file.Name,
            file.ExportedAt,
            file.Memories.Count,
            file.Characters.Select(characters => (characters.TeammateName, characters.FriendName)).ToList(),
            loginName);
    }

    /// <summary>
    /// Imports a friend. If the player still has this friend, it only gets what it doesn't remember anymore.
    /// </summary>
    /// <param name="content">The content of the file.</param>
    /// <param name="loginName">The login name of the player whose friend it is.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The result.</returns>
    [AdminOperation(AdminRole.Administrator, ReadOnly = false)]
    [NotExposedToAgents(PrivateReason)]
    public ValueTask<TeammateImportResult> ImportAsync(string content, string loginName, CancellationToken cancellationToken)
    {
        var (file, status) = TeammateFile.Read(content);
        return file is null
            ? ValueTask.FromResult(new TeammateImportResult(status))
            : executor.ExecuteAsync(
                AdminRoles.Administrator,
                "teammate_import",
                new { loginName, file.ExportedAt, characters = file.Characters.Count, memories = file.Memories.Count },
                _ => this.ImportAsync(file, loginName, cancellationToken),
                cancellationToken,
                result => result.Status == TeammateImportStatus.Ok);
    }

    private static IReadOnlyList<TeammateProfile> OrderByLatest(IEnumerable<TeammateProfile> person)
        => person.OrderByDescending(profile => profile.IsActive).ThenByDescending(profile => profile.LastAdoptedAt).ToList();

    private static string GetName(TeammateProfile profile) => profile.OldFriendName.Length > 0 ? profile.OldFriendName : profile.TeammateName;

    private static DateTime ToUtc(DateTime time) => time.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(time, DateTimeKind.Utc) : time.ToUniversalTime();

    /// <summary>
    /// Removes the only character which can't be stored.
    /// </summary>
    private static string ToText(string text) => text.Replace("\0", string.Empty, StringComparison.Ordinal);

    private static async ValueTask<Guid?> FindBotAsync(IPlayerContext context, string name, CancellationToken cancellationToken)
        => await context.GetAccountByCharacterNameAsync(name, cancellationToken).ConfigureAwait(false) is { IsBot: true } account
            ? account.Characters.FirstOrDefault(character => character.Name == name)?.GetId()
            : null;

    private async ValueTask<TeammateImportResult> ImportAsync(TeammateFile file, string loginName, CancellationToken cancellationToken)
    {
        using var context = await this.CreateContextAsync(cancellationToken).ConfigureAwait(false);
        var account = (await context.FindAccountCharactersAsync([loginName.Trim()], true, cancellationToken).ConfigureAwait(false))
            .GroupBy(character => character.AccountId)
            .MaxBy(characters => characters.First().LoginName == loginName.Trim());
        if (account is null)
        {
            return new TeammateImportResult(TeammateImportStatus.UnknownAccount);
        }

        var played = new List<(TeammateFile.PlayedCharacters File, Guid? TeammateId, Guid? FriendId)>();
        foreach (var characters in file.Characters)
        {
            played.Add((
                characters,
                await FindBotAsync(context, characters.TeammateName, cancellationToken).ConfigureAwait(false),
                account.FirstOrDefault(character => character.CharacterName == characters.FriendName)?.CharacterId));
        }

        // A bot which isn't here couldn't be asked to come back. As an old friend, it can be another bot.
        var isOldFriend = file.OldFriendName.Length > 0 || played.Count > 1 || played[0].TeammateId is null || played[0].FriendId is null;
        var oldFriendName = isOldFriend ? ToText(file.Name) : string.Empty;
        var stored = await repository.GetProfilesAsync(cancellationToken).ConfigureAwait(false);
        var known = OrderByLatest(stored.Where(profile => (profile.FriendAccountId == account.Key || profile.FriendAccountId == Guid.Empty)
                                                          && string.Equals(profile.OldFriendName, oldFriendName, StringComparison.OrdinalIgnoreCase)));
        var background = isOldFriend && known.FirstOrDefault(profile => profile.Background.Length > 0) is { } described ? described.Background : ToText(file.Background);
        var added = new List<TeammateProfile>();
        var profiles = new List<TeammateProfile>();
        foreach (var (characters, teammateId, friendId) in played)
        {
            var profile = known.Concat(added).FirstOrDefault(profile =>
                (teammateId is null ? profile.TeammateName == characters.TeammateName : profile.TeammateId == teammateId)
                && (friendId is null ? profile.FriendName == characters.FriendName : profile.FriendId == friendId));
            if (profile is null)
            {
                profile = new TeammateProfile
                {
                    TeammateId = teammateId ?? Guid.NewGuid(),
                    TeammateName = ToText(characters.TeammateName),
                    FriendId = friendId ?? Guid.NewGuid(),
                    FriendName = ToText(characters.FriendName),
                    FriendAccountId = account.Key,
                    AdoptedAt = ToUtc(characters.AdoptedAt),
                    LastAdoptedAt = ToUtc(characters.LastAdoptedAt),
                    IsActive = characters.IsActive
                               && teammateId is not null
                               && friendId is not null
                               && !stored.Concat(added).Any(other => other.IsActive && other.FriendId == friendId),
                    OldFriendName = oldFriendName,
                    Background = background,

                    // Another character with the same name can have another class, so that the decisions don't fit.
                    Choices = teammateId == characters.TeammateId ? characters.Choices.ToJsonString() : "{}",
                };
                added.Add(profile);
            }

            profiles.Add(profile);
        }

        var remembered = (await this.GetMemoryAsync(isOldFriend ? known : profiles.Except(added), cancellationToken).ConfigureAwait(false))
            .Select(entry => (entry.At, entry.Kind, entry.Text))
            .ToHashSet();
        var memories = file.Memories
            .Select(memory => new TeammateMemoryEntry { ProfileId = profiles[memory.Character].Id, At = ToUtc(memory.At), Kind = memory.Kind, Text = ToText(memory.Text) })
            .Where(entry => remembered.Add((entry.At, entry.Kind, entry.Text)))
            .ToList();
        await repository.AddAsync(added, memories, cancellationToken).ConfigureAwait(false);
        await this.ReloadAsync().ConfigureAwait(false);
        return new TeammateImportResult(TeammateImportStatus.Ok, profiles[0].Id, memories.Count, file.Memories.Count - memories.Count);
    }

    private async ValueTask<IPlayerContext> CreateContextAsync(CancellationToken cancellationToken)
        => persistence.CreateNewPlayerContext(await configurations.GetOwnerAsync(cancellationToken: cancellationToken).ConfigureAwait(false));

    private async ValueTask<IReadOnlyList<TeammateProfile>> GetPersonAsync(Guid profileId, CancellationToken cancellationToken)
    {
        var profiles = await repository.GetProfilesAsync(cancellationToken).ConfigureAwait(false);
        var key = profiles.FirstOrDefault(profile => profile.Id == profileId)?.GetPersonKey()
            ?? throw new AdminResourceNotFoundException("This friend doesn't exist anymore.", nameof(profileId));
        return OrderByLatest(profiles.Where(profile => profile.GetPersonKey() == key));
    }

    private ValueTask<IReadOnlyList<TeammateMemoryEntry>> GetMemoryAsync(IEnumerable<TeammateProfile> person, CancellationToken cancellationToken)
        => repository.GetMemoryAsync(person.Select(profile => profile.Id).ToList(), cancellationToken);

    private async ValueTask<TeammateFile> CreateFileAsync(IReadOnlyList<TeammateProfile> person, CancellationToken cancellationToken)
        => TeammateFile.Create(person, await this.GetMemoryAsync(person, cancellationToken).ConfigureAwait(false), time.GetUtcNow().UtcDateTime);

    private async ValueTask ReloadAsync()
    {
        foreach (var plugIn in this.PlugIns)
        {
            await plugIn.ReloadAsync().ConfigureAwait(false);
        }
    }
}
