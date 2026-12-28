// <copyright file="AiFriends.razor.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Web.AdminPanel.Pages;

using System.IO;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using MUnique.OpenMU.Web.AdminPanel.Operations;
using MUnique.OpenMU.Web.AdminPanel.Operations.Teammates;
using MUnique.OpenMU.Web.AdminPanel.Properties;
using MUnique.OpenMU.Web.Shared;
using MUnique.OpenMU.Web.Shared.Components.Modal;
using MUnique.OpenMU.Web.Shared.Components.Toast;

/// <summary>
/// The page which lists the friends who talk with the help of a language model, and exports, imports and deletes them.
/// </summary>
public partial class AiFriends : ComponentBase
{
    /// <summary>
    /// The highest size of a file. Years of conversations are much smaller.
    /// </summary>
    private const long MaximumFileSize = 100 * 1024 * 1024;

    private IReadOnlyList<TeammateFriend>? _friends;
    private TeammateBrain? _brain;
    private bool _isCheckingBrain = true;
    private bool _isWorking;
    private string? _message;

    private string _importContent = string.Empty;
    private TeammateImportPreview? _import;
    private string _importLoginName = string.Empty;
    private string? _importError;
    private int _fileInputVersion;

    [Inject]
    private TeammateOperations Operations { get; set; } = null!;

    [Inject]
    private IModalService ModalService { get; set; } = null!;

    [Inject]
    private IToastService ToastService { get; set; } = null!;

    [Inject]
    private IJSRuntime JavaScript { get; set; } = null!;

    [Inject]
    private ILogger<AiFriends> Logger { get; set; } = null!;

    /// <inheritdoc />
    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        // Operations need an interactive circuit, so nothing can be loaded while the page is prerendered.
        if (firstRender)
        {
            await this.RefreshAsync().ConfigureAwait(true);
        }
    }

    private async Task RefreshAsync()
    {
        await this.RunAsync(this.LoadAsync).ConfigureAwait(true);

        // It takes a few seconds when the brain doesn't run.
        this._isCheckingBrain = true;
        this.StateHasChanged();
        try
        {
            this._brain = await this.Operations.GetBrainAsync(default).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Error checking the brain of the AI friends.");
        }
        finally
        {
            this._isCheckingBrain = false;
            this.StateHasChanged();
        }
    }

    private async ValueTask LoadAsync()
    {
        this._friends = await this.Operations.GetFriendsAsync(default).ConfigureAwait(true);
    }

    private Task ExportAsync(TeammateFriend friend) => this.RunAsync(async () =>
    {
        var (fileName, content) = await this.Operations.ExportAsync(friend.ProfileId, default).ConfigureAwait(true);
        await this.JavaScript.DownloadTextAsync(fileName, content).ConfigureAwait(true);
    });

    private async Task DeleteAsync(TeammateFriend friend)
    {
        if (!await this.ModalService.ShowQuestionAsync(Resources.Delete, string.Format(Resources.AiFriendDeleteQuestion, friend.Name, friend.MemoryCount)).ConfigureAwait(true))
        {
            return;
        }

        await this.RunAsync(async () =>
        {
            var path = await this.Operations.DeleteAsync(friend.ProfileId, default).ConfigureAwait(true);
            this._message = string.Format(Resources.AiFriendDeleted, friend.Name, path);
            await this.LoadAsync().ConfigureAwait(true);
        }).ConfigureAwait(true);
    }

    private Task OnFileChangeAsync(InputFileChangeEventArgs e) => this.RunAsync(async () =>
    {
        this._import = null;
        this._importError = null;
        await using var stream = e.File.OpenReadStream(MaximumFileSize);
        using var reader = new StreamReader(stream);
        this._importContent = await reader.ReadToEndAsync().ConfigureAwait(true);
        var preview = await this.Operations.PreviewImportAsync(this._importContent, default).ConfigureAwait(true);
        this._importError = this.GetError(preview.Status);
        if (preview.Status == TeammateImportStatus.Ok)
        {
            this._import = preview;
            this._importLoginName = preview.LoginName ?? string.Empty;
        }
    });

    private Task ImportAsync() => this.RunAsync(async () =>
    {
        var result = await this.Operations.ImportAsync(this._importContent, this._importLoginName, default).ConfigureAwait(true);
        this._importError = this.GetError(result.Status);
        if (result.Status != TeammateImportStatus.Ok)
        {
            return;
        }

        this._message = string.Format(Resources.AiFriendImported, this._import?.Name, result.AddedCount, result.KnownCount);
        this._import = null;
        this._importContent = string.Empty;
        this._fileInputVersion++;
        await this.LoadAsync().ConfigureAwait(true);
    });

    private string? GetError(TeammateImportStatus status) => status switch
    {
        TeammateImportStatus.Ok => null,
        TeammateImportStatus.NewerVersion => Resources.AiFriendImportNewer,
        TeammateImportStatus.UnknownAccount => string.Format(Resources.AiFriendImportUnknownAccount, this._importLoginName),
        _ => Resources.AiFriendImportInvalid,
    };

    private async Task RunAsync(Func<ValueTask> action)
    {
        this._isWorking = true;
        this._message = null;
        this.StateHasChanged();
        try
        {
            await action().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Error managing the AI friends.");
            this.ToastService.ShowError(ex is AdminOperationException ? ex.Message : string.Format(Resources.UnexpectedErrorOccurred, ex.Message));
            this._friends ??= [];
        }
        finally
        {
            this._isWorking = false;
            this.StateHasChanged();
        }
    }
}
