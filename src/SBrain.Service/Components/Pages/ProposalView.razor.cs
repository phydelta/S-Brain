using Microsoft.AspNetCore.Components;
using Phydelta.Ph4Blazor;
using SBrain.Vault;

namespace SBrain.Service.Components.Pages;

public partial class ProposalView
{
    private OpenedProposal? _opened;
    private string? _openedId;
    private string _reason = "";
    private string? _problem;
    private IReadOnlyList<string> _errors = [];
    private bool _busy;
    private bool _loaded;

    [Inject] private ProposalDesk Desk { get; set; } = null!;
    [Inject] private ToastService Toasts { get; set; } = null!;
    [Inject] private ConfirmService Confirm { get; set; } = null!;

    [Parameter] public string Id { get; set; } = "";
    [SupplyParameterFromQuery(Name = "vault")] private string? VaultName { get; set; }
    [CascadingParameter] private SBrain.Service.Components.Shell.ShellFrame? Frame { get; set; }

    protected override async Task OnParametersSetAsync()
    {
        if (_openedId == Id)
        {
            return;
        }
        _openedId = Id;
        (_loaded, _reason, _problem, _errors) = (false, "", null, []);
        await RunAsync(LoadAsync);
        _loaded = true;
    }

    private async Task LoadAsync() => _opened = await Desk.OpenAsync(Id, CancellationToken.None);

    private Task ApproveAsync() => RunAsync(async () =>
    {
        var result = await Desk.ApproveAsync(_opened!.Proposal, CancellationToken.None);
        switch (result.Outcome)
        {
            case VaultSyncWriteOutcome.Confirmed:
                Toasts.Show(string.Format(Text["Approved_Ok"].Value, Short(result.Revision)), new ToastOptions { Color = Color.Success });
                _problem = result.Incomplete is { } incomplete ? string.Format(Text["Approve_Incomplete"].Value, string.Join(", ", incomplete)) : null;
                break;
            case VaultSyncWriteOutcome.Conflict:
                _problem = Text["Approve_Conflict"].Value;
                break;
            case VaultSyncWriteOutcome.Unchanged:
                _problem = Text["Approve_Unchanged"].Value;
                break;
            default:
                (_problem, _errors) = (Text["Approve_Invalid"].Value, result.Errors ?? []);
                break;
        }
        Frame?.Refresh();
        await LoadAsync();
    });

    private Task RejectAsync() => RunAsync(async () =>
    {
        var confirmed = await Confirm.ConfirmAsync(new ConfirmOptions
        {
            Title = Text["RejectConfirm_Title"].Value,
            Message = Text["RejectConfirm_Text"].Value,
            ConfirmText = Text["Reject"].Value,
            CancelText = Text["Cancel"].Value,
            Color = Color.Danger
        });
        if (!confirmed)
        {
            return;
        }
        if (await Desk.RejectAsync(_opened!.Proposal, _reason, CancellationToken.None))
        {
            Toasts.Show(Text["Rejected_Ok"].Value, new ToastOptions { Color = Color.Info });
        }
        else
        {
            _problem = Text["AlreadyDecided"].Value;
        }
        Frame?.Refresh();
        await LoadAsync();
    });

    private async Task RunAsync(Func<Task> action)
    {
        if (_busy)
        {
            return;
        }
        (_busy, _problem, _errors) = (true, null, []);
        try
        {
            await action();
        }
        catch (Exception error) when (error is KeyNotFoundException or InvalidOperationException or IOException or ArgumentException
                                          or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
        {
            _problem = string.Format(Text["Failed"].Value, error.Message);
        }
        finally
        {
            _busy = false;
        }
    }

    private static IEnumerable<(string Key, string Value)> Details(VaultOperationRequest request)
    {
        if (request.Source is { } source)
        {
            yield return ("Meta_Source", source);
        }
        if (request.Question is { } question)
        {
            yield return ("Meta_Question", question);
        }
        if ((request.Reason ?? request.Summary ?? request.Note) is { } note)
        {
            yield return ("Meta_Note", note);
        }
    }

    private static string Short(string commit) => commit.Length > 12 ? commit[..12] : commit;
}
