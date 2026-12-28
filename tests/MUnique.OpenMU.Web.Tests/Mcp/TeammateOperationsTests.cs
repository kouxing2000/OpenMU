// <copyright file="TeammateOperationsTests.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Web.Tests.Mcp;

using System.IO;
using System.Threading;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using MUnique.OpenMU.DataModel.Configuration;
using MUnique.OpenMU.DataModel.Entities;
using MUnique.OpenMU.Interfaces;
using MUnique.OpenMU.Persistence;
using MUnique.OpenMU.Persistence.InMemory;
using MUnique.OpenMU.Persistence.Teammates;
using MUnique.OpenMU.Web.AdminPanel.Operations;
using MUnique.OpenMU.Web.AdminPanel.Operations.Teammates;

/// <summary>Tests of the <see cref="TeammateOperations"/>.</summary>
[TestFixture]
public sealed class TeammateOperationsTests
{
    private const string PlayerLogin = "player";
    private const string PlayerCharacter = "Hero";

    private static readonly DateTime Start = new(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);

    private string _folder = null!;

    /// <summary>Chooses a new folder for the backups.</summary>
    [SetUp]
    public void SetUp() => this._folder = Path.Combine(TestContext.CurrentContext.WorkDirectory, $"friends-{Guid.NewGuid():N}");

    /// <summary>Deletes the backups.</summary>
    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(this._folder))
        {
            Directory.Delete(this._folder, true);
        }
    }

    /// <summary>An old friend is listed once with all characters, and an ordinary bot is somebody else.</summary>
    [Test]
    public async Task EachPersonIsListedOnceAsync()
    {
        var server = await this.CreateServerAsync("Alpha", "Beta").ConfigureAwait(false);
        await server.AddFriendAsync("小明", ("Alpha", "my cat is called Bean"), ("Beta", "I like tea")).ConfigureAwait(false);
        await server.AddFriendAsync(string.Empty, ("Alpha", "hello")).ConfigureAwait(false);

        var friends = await server.Operations.GetFriendsAsync(default).ConfigureAwait(false);
        Assert.That(friends.Select(friend => friend.Name), Is.EquivalentTo(new[] { "小明", "Alpha" }));
        var old = friends.Single(friend => friend.IsOldFriend);
        Assert.That((old.LoginName, old.MemoryCount, old.Background), Is.EqualTo((PlayerLogin, 2, "About 小明")));
        Assert.That(old.Characters.Select(characters => characters.TeammateName), Is.EqualTo(new[] { "Beta", "Alpha" }));
        Assert.That(old.LastTalkAt, Is.EqualTo(Start.AddMinutes(1)));

        // Any of the characters stands for the friend.
        foreach (var characters in old.Characters)
        {
            var memory = await server.Operations.GetMemoryAsync(characters.ProfileId, null, string.Empty, 0, 10, default).ConfigureAwait(false);
            Assert.That(memory.Entries.Select(entry => entry.Text), Is.EqualTo(new[] { "I like tea", "my cat is called Bean" }));
        }

        var found = await server.Operations.GetMemoryAsync(old.ProfileId, TeammateMemoryKind.FriendSaid, "BEAN", 0, 10, default).ConfigureAwait(false);
        Assert.That((found.Total, found.Entries.Single().Text), Is.EqualTo((1, "my cat is called Bean")));
        Assert.That((await server.Operations.GetMemoryAsync(old.ProfileId, TeammateMemoryKind.Note, string.Empty, 0, 10, default).ConfigureAwait(false)).Total, Is.Zero);
    }

    /// <summary>One wrong entry can be deleted, but only by the page of the friend who remembers it.</summary>
    [Test]
    public async Task OneEntryIsForgottenAsync()
    {
        var server = await this.CreateServerAsync("Alpha", "Beta").ConfigureAwait(false);
        var ming = await server.AddFriendAsync("小明", ("Alpha", "wrong"), ("Beta", "right")).ConfigureAwait(false);
        var other = await server.AddFriendAsync(string.Empty, ("Beta", "hello")).ConfigureAwait(false);
        var wrong = (await server.Operations.GetMemoryAsync(ming, null, "wrong", 0, 10, default).ConfigureAwait(false)).Entries.Single();

        Assert.That(await server.Operations.DeleteMemoryAsync(other, wrong.Id, default).ConfigureAwait(false), Is.False);
        Assert.That(await server.Operations.DeleteMemoryAsync(ming, wrong.Id, default).ConfigureAwait(false), Is.True);
        Assert.That((await server.Operations.GetMemoryAsync(ming, null, string.Empty, 0, 10, default).ConfigureAwait(false)).Entries.Single().Text, Is.EqualTo("right"));
    }

    /// <summary>An unbound friend keeps the memory.</summary>
    [Test]
    public async Task UnboundFriendKeepsTheMemoryAsync()
    {
        var server = await this.CreateServerAsync("Alpha").ConfigureAwait(false);
        var id = await server.AddFriendAsync(string.Empty, ("Alpha", "hello")).ConfigureAwait(false);

        Assert.That(await server.Operations.UnbindAsync(id, default).ConfigureAwait(false), Is.True);
        Assert.That(await server.Operations.UnbindAsync(id, default).ConfigureAwait(false), Is.False);
        var friend = (await server.Operations.GetFriendsAsync(default).ConfigureAwait(false)).Single();
        Assert.That((friend.IsActive, friend.MemoryCount), Is.EqualTo((false, 1)));
    }

    /// <summary>A deleted friend comes back from the automatic backup exactly as before.</summary>
    [Test]
    public async Task DeletedFriendComesBackFromTheBackupAsync()
    {
        var server = await this.CreateServerAsync("Alpha", "Beta").ConfigureAwait(false);
        var ming = await server.AddFriendAsync("小明", ("Alpha", "my cat is called Bean"), ("Beta", "I like tea")).ConfigureAwait(false);
        await server.AddFriendAsync("小红", ("Alpha", "hello")).ConfigureAwait(false);
        var before = await server.DescribeAsync("小明").ConfigureAwait(false);

        var path = await server.Operations.DeleteAsync(ming, default).ConfigureAwait(false);
        Assert.That((await server.Operations.GetFriendsAsync(default).ConfigureAwait(false)).Select(friend => friend.Name), Is.EqualTo(new[] { "小红" }));
        Assert.That(async () => await server.Operations.DeleteAsync(ming, default).ConfigureAwait(false), Throws.InstanceOf<AdminResourceNotFoundException>());

        Assert.That(Path.GetDirectoryName(path), Is.EqualTo(this._folder));
        var content = await File.ReadAllTextAsync(path).ConfigureAwait(false);
        Assert.That(content, Does.Contain("小明"), "Everybody can read it.");
        var preview = await server.Operations.PreviewImportAsync(content, default).ConfigureAwait(false);
        Assert.That((preview.Status, preview.Name, preview.MemoryCount, preview.LoginName), Is.EqualTo((TeammateImportStatus.Ok, "小明", 2, PlayerLogin)));

        var result = await server.Operations.ImportAsync(content, PlayerLogin, default).ConfigureAwait(false);
        Assert.That((result.Status, result.AddedCount, result.KnownCount), Is.EqualTo((TeammateImportStatus.Ok, 2, 0)));
        Assert.That(await server.DescribeAsync("小明").ConfigureAwait(false), Is.EqualTo(before));

        // Again, there is nothing new.
        result = await server.Operations.ImportAsync(content, PlayerLogin, default).ConfigureAwait(false);
        Assert.That((result.AddedCount, result.KnownCount), Is.EqualTo((0, 2)));
        Assert.That(await server.DescribeAsync("小明").ConfigureAwait(false), Is.EqualTo(before));
    }

    /// <summary>Nothing is deleted when it can't be saved before.</summary>
    [Test]
    public async Task NothingIsDeletedWithoutBackupAsync()
    {
        await File.WriteAllTextAsync(this._folder, "A file instead of the folder.").ConfigureAwait(false);
        try
        {
            var server = await this.CreateServerAsync("Alpha").ConfigureAwait(false);
            var id = await server.AddFriendAsync(string.Empty, ("Alpha", "hello")).ConfigureAwait(false);
            Assert.That(async () => await server.Operations.DeleteAsync(id, default).ConfigureAwait(false), Throws.InstanceOf<IOException>());
            Assert.That((await server.Operations.GetFriendsAsync(default).ConfigureAwait(false)).Single().MemoryCount, Is.EqualTo(1));
        }
        finally
        {
            File.Delete(this._folder);
        }
    }

    /// <summary>
    /// On another computer, the characters are found by their names. A bot which doesn't exist there becomes an old friend, who
    /// can be any bot, so that nothing is lost.
    /// </summary>
    [Test]
    public async Task FriendMovesToAnotherComputerAsync()
    {
        var server = await this.CreateServerAsync("Alpha", "Beta").ConfigureAwait(false);
        var alpha = await server.AddFriendAsync(string.Empty, ("Alpha", "I am here")).ConfigureAwait(false);
        var beta = await server.AddFriendAsync(string.Empty, ("Beta", "I am not here")).ConfigureAwait(false);
        var other = await this.CreateServerAsync("Alpha", "Gamma").ConfigureAwait(false);

        Assert.That((await other.Operations.ImportAsync((await server.Operations.ExportAsync(alpha, default).ConfigureAwait(false)).Content, "nobody", default).ConfigureAwait(false)).Status, Is.EqualTo(TeammateImportStatus.UnknownAccount));
        Assert.That((await other.Operations.ImportAsync((await server.Operations.ExportAsync(alpha, default).ConfigureAwait(false)).Content, "Alpha-bots", default).ConfigureAwait(false)).Status, Is.EqualTo(TeammateImportStatus.UnknownAccount), "A bot has no friends.");
        foreach (var id in new[] { alpha, beta, beta })
        {
            var (_, content) = await server.Operations.ExportAsync(id, default).ConfigureAwait(false);
            Assert.That((await other.Operations.ImportAsync(content, PlayerLogin, default).ConfigureAwait(false)).Status, Is.EqualTo(TeammateImportStatus.Ok));
        }

        var profiles = (await other.Repository.GetProfilesAsync().ConfigureAwait(false)).OrderBy(profile => profile.TeammateName).ToList();
        Assert.That(profiles.Select(profile => profile.OldFriendName), Is.EqualTo(new[] { string.Empty, "Beta" }));
        Assert.That(profiles[0].TeammateId, Is.EqualTo(other.BotIds["Alpha"]).And.Not.EqualTo(server.BotIds["Alpha"]));
        Assert.That(profiles.Select(profile => profile.FriendId), Is.All.EqualTo(other.PlayerCharacterId));
        Assert.That(profiles.Select(profile => profile.IsActive), Is.EqualTo(new[] { true, false }));
        Assert.That(profiles.Select(profile => profile.Choices), Is.All.EqualTo("{}"), "The other bot with this name could have another class.");
        Assert.That((await other.Operations.GetFriendsAsync(default).ConfigureAwait(false)).Select(friend => friend.MemoryCount), Is.All.EqualTo(1));
    }

    /// <summary>Whatever isn't the file of a friend is refused.</summary>
    /// <param name="content">The content of the file.</param>
    /// <param name="expected">The expected status.</param>
    [TestCase("", TeammateImportStatus.InvalidFile)]
    [TestCase("[]", TeammateImportStatus.InvalidFile)]
    [TestCase("{\"format\":1}", TeammateImportStatus.InvalidFile)]
    [TestCase("{\"format\":\"openmu-ai-friend\",\"version\":1}", TeammateImportStatus.InvalidFile)]
    [TestCase("{\"format\":\"openmu-ai-friend\",\"version\":1,\"characters\":[],\"memories\":[]}", TeammateImportStatus.InvalidFile)]
    [TestCase("{\"format\":\"openmu-ai-friend\",\"version\":1,\"characters\":[null],\"memories\":[]}", TeammateImportStatus.InvalidFile)]
    [TestCase("{\"format\":\"openmu-ai-friend\",\"version\":2,\"everything\":\"else\"}", TeammateImportStatus.NewerVersion)]
    public async Task OtherFilesAreRefusedAsync(string content, TeammateImportStatus expected)
    {
        var server = await this.CreateServerAsync().ConfigureAwait(false);
        Assert.That((await server.Operations.PreviewImportAsync(content, default).ConfigureAwait(false)).Status, Is.EqualTo(expected));
        Assert.That((await server.Operations.ImportAsync(content, PlayerLogin, default).ConfigureAwait(false)).Status, Is.EqualTo(expected));
        Assert.That(await server.Repository.GetProfilesAsync().ConfigureAwait(false), Is.Empty);
    }

    /// <summary>Creates a server with a player and some bots.</summary>
    /// <param name="folder">The folder of the backups.</param>
    /// <param name="botNames">The names of the bots.</param>
    /// <returns>The server.</returns>
    internal static async ValueTask<TestServer> CreateServerAsync(string folder, params string[] botNames)
    {
        var persistence = new InMemoryPersistenceContextProvider();
        using var context = persistence.CreateNewContext();
        var configuration = context.CreateNew<GameConfiguration>();
        var playerId = AddAccount(PlayerLogin, PlayerCharacter, false);
        var botIds = botNames.ToDictionary(name => name, name => AddAccount($"{name}-bots", name, true));
        await context.SaveChangesAsync().ConfigureAwait(false);

        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(configuration);
        var servers = new Mock<IServerProvider>();
        servers.SetupGet(s => s.Servers).Returns([]);
        var repository = new InMemoryTeammateRepository();
        var operations = new TeammateOperations(
            repository,
            persistence,
            source.Object,
            servers.Object,
            new TeammateBackupFolder(folder),
            AdminOperationTestServices.CreateExecutor(),
            TimeProvider.System,
            NullLogger<TeammateOperations>.Instance);
        using var playerContext = persistence.CreateNewPlayerContext(configuration);
        var accountId = (await playerContext.GetAccountIdByLoginNameAsync(PlayerLogin).ConfigureAwait(false))!.Value;
        return new TestServer(operations, repository, accountId, playerId, botIds);

        Guid AddAccount(string loginName, string characterName, bool isBot)
        {
            var account = context.CreateNew<Account>();
            account.LoginName = loginName;
            account.IsBot = isBot;
            var character = context.CreateNew<Character>();
            character.Name = characterName;
            account.Characters.Add(character);
            return character.GetId();
        }
    }

    private ValueTask<TestServer> CreateServerAsync(params string[] botNames) => CreateServerAsync(this._folder, botNames);

    /// <summary>A server for the tests.</summary>
    /// <param name="Operations">The operations.</param>
    /// <param name="Repository">The repository.</param>
    /// <param name="AccountId">The identifier of the account of the player.</param>
    /// <param name="PlayerCharacterId">The identifier of the character of the player.</param>
    /// <param name="BotIds">The identifiers of the bots by their names.</param>
    internal sealed record TestServer(TeammateOperations Operations, InMemoryTeammateRepository Repository, Guid AccountId, Guid PlayerCharacterId, IReadOnlyDictionary<string, Guid> BotIds)
    {
        /// <summary>Adds a friend with one thing which the player said to each of the bots. The last bot still is this friend.</summary>
        /// <param name="oldFriendName">The name of the old friend; empty, if it's just a bot.</param>
        /// <param name="lines">The names of the bots, and what the player said.</param>
        /// <returns>The identifier of the friend.</returns>
        public async ValueTask<Guid> AddFriendAsync(string oldFriendName, params (string BotName, string Text)[] lines)
        {
            var isOneActive = (await this.Repository.GetProfilesAsync().ConfigureAwait(false)).Any(profile => profile.IsActive);
            var profiles = lines.Select((line, index) => new TeammateProfile
            {
                TeammateId = this.BotIds[line.BotName],
                TeammateName = line.BotName,
                FriendId = this.PlayerCharacterId,
                FriendName = PlayerCharacter,
                FriendAccountId = this.AccountId,
                AdoptedAt = Start.AddMinutes(index),
                LastAdoptedAt = Start.AddMinutes(index),
                IsActive = !isOneActive && index == lines.Length - 1,
                OldFriendName = oldFriendName,
                Background = oldFriendName.Length > 0 ? $"About {oldFriendName}" : string.Empty,
                Choices = "{\"TwoWeapons\":true}",
            }).ToList();
            await this.Repository.AddAsync(
                profiles,
                lines.Select((line, index) => new TeammateMemoryEntry { ProfileId = profiles[index].Id, At = Start.AddMinutes(index), Kind = TeammateMemoryKind.FriendSaid, Text = line.Text }).ToList()).ConfigureAwait(false);
            return profiles[^1].Id;
        }

        /// <summary>Describes everything which is stored about a friend, except the identifiers.</summary>
        /// <param name="oldFriendName">The name of the old friend.</param>
        /// <returns>The description.</returns>
        public async ValueTask<IReadOnlyList<object>> DescribeAsync(string oldFriendName)
        {
            var profiles = (await this.Repository.GetProfilesAsync().ConfigureAwait(false)).Where(profile => profile.OldFriendName == oldFriendName).OrderBy(profile => profile.AdoptedAt).ToList();
            var memory = await this.Repository.GetMemoryAsync(profiles.Select(profile => profile.Id).ToList()).ConfigureAwait(false);
            return
            [
                .. profiles.Select(p => (p.TeammateId, p.TeammateName, p.FriendId, p.FriendName, p.FriendAccountId, p.AdoptedAt, p.LastAdoptedAt)),
                .. profiles.Select(p => (p.IsActive, p.Background, p.Choices)),
                .. memory.Select(entry => (profiles.FindIndex(profile => profile.Id == entry.ProfileId), entry.At, entry.Kind, entry.Text)),
            ];
        }
    }
}
