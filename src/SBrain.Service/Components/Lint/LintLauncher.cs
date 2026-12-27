using Microsoft.Extensions.Localization;
using Phydelta.Ph4Blazor;
using SBrain.Vault;
using SBrain.Service.Components.Lint;

namespace SBrain.Service;

/// <summary>Abre el diálogo de aceptar una excepción (UI-050). Necesita el <c>ModalHost</c> del marco.</summary>
internal sealed class LintLauncher(ModalService modals, IStringLocalizer<LintTexts> text)
{
    /// <returns>Si se ha aceptado.</returns>
    public async Task<bool> AcceptAsync(LintFinding finding)
    {
        var result = await modals.ShowAsync<AcceptExceptionForm>(new Dictionary<string, object?> { ["Finding"] = finding },
            new ModalOptions { Title = text["Accept_Title"].Value, Centered = true });
        return !result.Cancelled;
    }
}
