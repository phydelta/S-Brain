using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Localization;
using Phydelta.Ph4Blazor;
using SBrain.Vault;

namespace SBrain.Service.Components.Operations;

/// <summary>Lo común de los diálogos de renombrar, borrar y retirar: abrir, ejecutar y explicar lo que ha pasado.</summary>
public abstract class OperationForm : ComponentBase
{
    private string _operation = "", _vault = "", _target = "";

    [Inject] private OperationDesk Desk { get; set; } = null!;
    [Inject] private ToastService Toasts { get; set; } = null!;
    [Inject] protected IStringLocalizer<OperationsTexts> Text { get; set; } = null!;
    [CascadingParameter] private ModalReference? Modal { get; set; }

    private protected OpenedOperation? Opened { get; private set; }
    protected string? Problem { get; private set; }
    protected IReadOnlyList<string> Errors { get; private set; } = [];
    protected bool Busy { get; private set; }

    /// <summary>Vaults sin reescribir de un renombrado que ya está hecho: el diálogo sigue abierto para avisarlo.</summary>
    protected IReadOnlyList<string>? Incomplete { get; private set; }

    protected void Open(string operation, string vault, string target)
    {
        (_operation, _vault, _target) = (operation, vault, target);
        Guard(Reload);
    }

    /// <param name="closing">Lo que devuelve el diálogo si se confirma.</param>
    protected async Task ExecuteAsync(string? newSlug, string? newFolder, string closing)
    {
        if (Busy || Opened is not { } opened)
        {
            return;
        }
        (Busy, Problem, Errors) = (true, null, []);
        try
        {
            var result = await Desk.ExecuteAsync(opened, newSlug, newFolder);
            switch (result.Outcome)
            {
                case VaultSyncWriteOutcome.Confirmed when result.Incomplete is { } incomplete:
                    (Incomplete, Problem) = (incomplete, string.Format(Text["Incomplete"].Value, string.Join(", ", incomplete)));
                    break;
                case VaultSyncWriteOutcome.Confirmed:
                    Toasts.Show(Text["Done_" + _operation].Value, new ToastOptions { Color = Color.Success });
                    await Close(closing);
                    break;
                case VaultSyncWriteOutcome.Stale:
                    Reload();
                    Problem ??= Text["Stale"].Value;
                    break;
                default:
                    (Problem, Errors) = (Text["Invalid"].Value, result.Errors ?? []);
                    break;
            }
        }
        catch (Exception error) when (IsExpected(error))
        {
            Problem = Explain(error);
        }
        finally
        {
            Busy = false;
        }
    }

    protected Task Close(string result)
    {
        Modal?.Close(ModalResult.Ok(result));
        return Task.CompletedTask;
    }

    protected void Cancel() => Modal?.Cancel();

    private void Reload()
    {
        Opened = Desk.Open(_operation, _vault, _target);
        if (Opened is null)
        {
            Problem = Text["Missing"].Value;
        }
    }

    private void Guard(Action action)
    {
        try
        {
            action();
        }
        catch (Exception error) when (IsExpected(error))
        {
            Problem = Explain(error);
        }
    }

    private string Explain(Exception error) =>
        string.Format(Text[error is UnreadableReferencesException ? "Unreadable" : "Failed"].Value, error.Message);

    private static bool IsExpected(Exception error) => RepositoryRuntime.IsOperational(error) ||
        error is InvalidOperationException or ArgumentException or KeyNotFoundException;
}
