// <copyright file="AiFriend.razor.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Web.AdminPanel.Pages;

using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;
using MUnique.OpenMU.Persistence.Teammates;
using MUnique.OpenMU.Web.AdminPanel.Operations;
using MUnique.OpenMU.Web.AdminPanel.Operations.Teammates;
using MUnique.OpenMU.Web.AdminPanel.Properties;
using MUnique.OpenMU.Web.Shared;
using MUnique.OpenMU.Web.Shared.Components.Modal;
using MUnique.OpenMU.Web.Shared.Components.Toast;

/// <summary>
/// The page which shows one friend who talks with the help of a language model: the characters, and everything it remembers.
/// </summary>
public partial class AiFriend : ComponentBase
{
    private const int PageSize = 50;

    private TeammateFriend? _friend;
    private TeammateMemoryPage _memory = new([], 0);
    private TeammateMemoryKind? _kind;
    private string _text = string.Empty;
    private int _offset;
    private bool _isLoaded;
    private bool _isWorking;

    /// <summary>
    /// Gets or sets the identifier of the friend, or of any of its characters.
    /// </summary>
    [Parameter]
    public Guid ProfileId { get; set; }

    [Inject]
    private TeammateOperations Operations { get; set; } = null!;

    [Inject]
    private IModalService ModalService { get; set; } = null!;

    [Inject]
    private IToastService ToastService { get; set; } = null!;

    [Inject]
    private ILogger<AiFriend> Logger { get; set; } = null!;

    private int TotalPages => Math.Max(1, (this._memory.Total + PageSize - 1) / PageSize);

    private string CallBackCommand => this._friend is { IsOldFriend: false } bot
        ? $"/adopt {bot.Name}"
        : $"/adopt {Resources.AiFriendBotPlaceholder} {this._friend?.Name}";

    /// <inheritdoc />
    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        // Operations need an interactive circuit, so nothing can be loaded while the page is prerendered.
        if (firstRender)
        {
            await this.RunAsync(this.LoadAsync).ConfigureAwait(true);
        }
    }

    private static string GetCaption(TeammateMemoryKind kind) => kind switch
    {
        TeammateMemoryKind.FriendSaid => Resources.AiFriendMemoryFriendSaid,
        TeammateMemoryKind.TeammateSaid => Resources.AiFriendMemoryTeammateSaid,
        TeammateMemoryKind.Event => Resources.AiFriendMemoryEvent,
        _ => Resources.AiFriendMemoryNote,
    };

    private static string GetBadge(TeammateMemoryKind kind) => kind switch
    {
        TeammateMemoryKind.FriendSaid => "text-bg-primary",
        TeammateMemoryKind.TeammateSaid => "text-bg-success",
        TeammateMemoryKind.Event => "text-bg-secondary",
        _ => "text-bg-info",
    };

    private async ValueTask LoadAsync()
    {
        this._friend = (await this.Operations.GetFriendsAsync(default).ConfigureAwait(true))
            .FirstOrDefault(friend => friend.Characters.Any(characters => characters.ProfileId == this.ProfileId));
        if (this._friend is not null)
        {
            await this.LoadMemoryAsync().ConfigureAwait(true);
        }
    }

    private async ValueTask LoadMemoryAsync()
    {
        this._memory = await this.Operations.GetMemoryAsync(this.ProfileId, this._kind, this._text, this._offset, PageSize, default).ConfigureAwait(true);
        if (this._memory.Entries.Count == 0 && this._offset > 0)
        {
            // The last entry of the last page was deleted.
            this._offset -= PageSize;
            await this.LoadMemoryAsync().ConfigureAwait(true);
        }
    }

    private Task OnKindChangedAsync(TeammateMemoryKind? kind)
    {
        this._kind = kind;
        this._offset = 0;
        return this.RunAsync(this.LoadMemoryAsync);
    }

    private Task OnTextChangedAsync(string text)
    {
        this._text = text;
        this._offset = 0;
        return this.RunAsync(this.LoadMemoryAsync);
    }

    private Task GoToPageAsync(int page)
    {
        this._offset = (page - 1) * PageSize;
        return this.RunAsync(this.LoadMemoryAsync);
    }

    private async Task UnbindAsync(TeammateCharacters characters)
    {
        if (await this.ModalService.ShowQuestionAsync(Resources.AiFriendUnbind, string.Format(Resources.AiFriendUnbindQuestion, characters.TeammateName)).ConfigureAwait(true))
        {
            await this.RunAsync(async () =>
            {
                await this.Operations.UnbindAsync(characters.ProfileId, default).ConfigureAwait(true);
                this.ToastService.ShowSuccess(string.Format(Resources.AiFriendUnbound, characters.TeammateName));
                await this.LoadAsync().ConfigureAwait(true);
            }).ConfigureAwait(true);
        }
    }

    private async Task DeleteAsync(TeammateMemoryEntry entry)
    {
        if (await this.ModalService.ShowQuestionAsync(Resources.Delete, string.Format(Resources.AiFriendDeleteMemoryQuestion, this._friend?.Name, entry.Text)).ConfigureAwait(true))
        {
            await this.RunAsync(async () =>
            {
                await this.Operations.DeleteMemoryAsync(this.ProfileId, entry.Id, default).ConfigureAwait(true);
                await this.LoadAsync().ConfigureAwait(true);
            }).ConfigureAwait(true);
        }
    }

    private async Task RunAsync(Func<ValueTask> action)
    {
        this._isWorking = true;
        this.StateHasChanged();
        try
        {
            await action().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Error managing the AI friend {ProfileId}.", this.ProfileId);
            this.ToastService.ShowError(ex is AdminOperationException ? ex.Message : string.Format(Resources.UnexpectedErrorOccurred, ex.Message));
        }
        finally
        {
            this._isLoaded = true;
            this._isWorking = false;
            this.StateHasChanged();
        }
    }
}
