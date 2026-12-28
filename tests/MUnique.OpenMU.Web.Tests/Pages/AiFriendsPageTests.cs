// <copyright file="AiFriendsPageTests.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Web.Tests.Pages;

using System.Globalization;
using System.IO;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using MUnique.OpenMU.Web.AdminPanel.Pages;
using MUnique.OpenMU.Web.AdminPanel.Properties;
using MUnique.OpenMU.Web.Shared.Components.Modal;
using MUnique.OpenMU.Web.Shared.Components.Toast;
using MUnique.OpenMU.Web.Tests.Mcp;
using MUnique.OpenMU.Web.Tests.NetworkAnalyzer;

/// <summary>
/// Tests for the pages <see cref="AiFriends"/> and <see cref="AiFriend"/>.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class AiFriendsPageTests
{
    private static readonly TimeSpan LoadTimeout = TimeSpan.FromSeconds(10);

    private BunitContext _context = null!;
    private CultureInfo _previousUiCulture = null!;
    private TeammateOperationsTests.TestServer _server = null!;
    private TestModalService _modal = null!;
    private string _folder = null!;

    /// <summary>
    /// Sets up the pages.
    /// </summary>
    [SetUp]
    public async Task SetUpAsync()
    {
        this._previousUiCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        this._folder = Path.Combine(NUnit.Framework.TestContext.CurrentContext.WorkDirectory, $"friends-{Guid.NewGuid():N}");
        this._server = await TeammateOperationsTests.CreateServerAsync(this._folder, "Alpha", "Beta").ConfigureAwait(false);
        this._modal = new TestModalService(true);
        this._context = new BunitContext();
        this._context.JSInterop.Mode = JSRuntimeMode.Loose;
        this._context.Services.AddSingleton(this._server.Operations);
        this._context.Services.AddSingleton<IModalService>(this._modal);
        this._context.Services.AddSingleton(Mock.Of<IToastService>());
        this._context.Services.AddSingleton(Mock.Of<ILogger<AiFriends>>());
        this._context.Services.AddSingleton(Mock.Of<ILogger<AiFriend>>());
        this._context.ComponentFactories.AddStub<MUnique.OpenMU.Web.Shared.Components.Breadcrumb>();
    }

    /// <summary>
    /// Restores the culture and deletes the backups.
    /// </summary>
    [TearDown]
    public async Task TearDownAsync()
    {
        await this._context.DisposeAsync().ConfigureAwait(false);
        CultureInfo.CurrentUICulture = this._previousUiCulture;
        if (Directory.Exists(this._folder))
        {
            Directory.Delete(this._folder, true);
        }
    }

    /// <summary>
    /// A friend is deleted after a question, the page tells where the backup is, and this file brings the friend back.
    /// </summary>
    [Test]
    public async Task FriendIsDeletedAndImportedAgainAsync()
    {
        await this._server.AddFriendAsync("小明", ("Alpha", "my cat is called Bean"), ("Beta", "I like tea")).ConfigureAwait(false);
        var cut = this._context.Render<AiFriends>();
        cut.WaitForState(() => cut.Markup.Contains("小明"), LoadTimeout);
        Assert.That(cut.FindAll("#friends tbody tr"), Has.Count.EqualTo(1));
        Assert.That(cut.Find("#friends tbody tr").TextContent, Does.Contain("Alpha → Hero").And.Contain("Beta → Hero").And.Contain(Resources.AiFriendActive));
        cut.WaitForState(() => cut.Find("#brain").TextContent.Contains(Resources.AiFriendBrainUnavailable), LoadTimeout);

        cut.Find("#friends .btn-danger").Click();
        cut.WaitForState(() => cut.Markup.Contains(Resources.AiFriendsNone), LoadTimeout);
        Assert.That(this._modal.ShownDialogs, Has.Count.EqualTo(1));
        var backup = Directory.GetFiles(this._folder).Single();
        Assert.That(cut.Find("#message").TextContent, Does.Contain(backup));

        var input = cut.FindComponent<Microsoft.AspNetCore.Components.Forms.InputFile>();
        input.UploadFiles(InputFileContent.CreateFromText("{}", "other.json"));
        cut.WaitForState(() => cut.FindAll("#import-error").Count == 1, LoadTimeout);
        input.UploadFiles(InputFileContent.CreateFromText(await File.ReadAllTextAsync(backup).ConfigureAwait(false), "backup.json"));
        cut.WaitForState(() => cut.FindAll("#import").Count == 1, LoadTimeout);
        Assert.That(cut.FindAll("#import-error"), Is.Empty);
        Assert.That(cut.Find("#import-account").GetAttribute("value"), Is.EqualTo("player"));

        cut.Find("#import-account").Input("nobody");
        cut.Find("#import").Click();
        cut.WaitForState(() => cut.FindAll("#import-error").Count == 1, LoadTimeout);
        cut.Find("#import-account").Input("player");
        cut.Find("#import").Click();
        cut.WaitForState(() => cut.FindAll("#friends tbody strong").Count == 1, LoadTimeout);
        Assert.That(cut.FindAll("#import"), Is.Empty);
    }

    /// <summary>
    /// The page of a friend shows the memory. One entry can be deleted, and a character can be unbound.
    /// </summary>
    [Test]
    public async Task MemoryIsShownAndCorrectedAsync()
    {
        var id = await this._server.AddFriendAsync("小明", ("Alpha", "wrong"), ("Beta", "right")).ConfigureAwait(false);
        var cut = this._context.Render<AiFriend>(parameters => parameters.Add(page => page.ProfileId, id));
        cut.WaitForState(() => cut.FindAll("#memory tbody tr").Count == 2, LoadTimeout);
        Assert.That(cut.Markup, Does.Contain("About 小明"));

        cut.FindAll("#memory tbody tr").Single(row => row.TextContent.Contains("wrong")).QuerySelector("button")!.Click();
        cut.WaitForState(() => cut.FindAll("#memory tbody tr").Count == 1, LoadTimeout);
        Assert.That(cut.Find("#memory").TextContent, Does.Contain("right"));

        cut.Find("#characters .btn-warning").Click();
        cut.WaitForState(() => cut.FindAll("#call-back").Count == 1, LoadTimeout);
        Assert.That(cut.Find("#call-back").TextContent, Does.Contain($"/adopt {Resources.AiFriendBotPlaceholder} 小明"));
        Assert.That(this._modal.ShownDialogs, Has.Count.EqualTo(2));
    }

    /// <summary>
    /// The page tells when there is no such friend anymore.
    /// </summary>
    [Test]
    public void DeletedFriendIsReported()
    {
        var cut = this._context.Render<AiFriend>(parameters => parameters.Add(page => page.ProfileId, Guid.NewGuid()));
        cut.WaitForState(() => cut.Markup.Contains(Resources.AiFriendNotFound), LoadTimeout);
    }
}
