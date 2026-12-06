using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Localization;
using SBrain.Service.Components.Editing;

namespace SBrain.Service;

/// <summary>
/// Abre el diálogo «Nueva página» (UI-038) desde cualquier vista del marco y, si el propietario acepta, lleva al editor
/// en modo creación. Necesita el <c>ModalHost</c> del marco; sin él no hace nada.
/// </summary>
internal sealed class NewPageLauncher(Phydelta.Ph4Blazor.ModalService modals, NavigationManager navigation,
    IStringLocalizer<EditingTexts> text)
{
    /// <param name="vault">Vault de la vista actual, que el diálogo propone; <c>null</c> si la vista no es de un vault.</param>
    public async Task OpenAsync(string? vault = null)
    {
        var result = await modals.ShowAsync<NewPageForm>(
            new Dictionary<string, object?> { ["Vault"] = vault },
            new Phydelta.Ph4Blazor.ModalOptions { Title = text["New_Dialog_Title"].Value, Centered = true });
        if (!result.Cancelled && result.Data is string href)
        {
            navigation.NavigateTo(href);
        }
    }
}
