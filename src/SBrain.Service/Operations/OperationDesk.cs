using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Localization;
using SBrain.Service.Components.Operations;
using SBrain.Vault;

namespace SBrain.Service;

/// <summary>Marcador de los recursos de texto de renombrar, borrar y retirar (<c>Resources/OperationsTexts*.resx</c>,
/// UI-008).</summary>
public sealed class OperationsTexts;

/// <summary>Renombrar, borrar y retirar desde la web (UI-043, UI-044, UI-048), como propietario.</summary>
internal sealed class OperationDesk(VaultInstallation installation)
{
    /// <summary>Lo que se va a cambiar y sus referencias entrantes en este momento; <c>null</c> si ya no existe.</summary>
    /// <param name="target">Slug de la página o ruta del fichero de <c>raw/</c>.</param>
    public OpenedOperation? Open(string operation, string vault, string target)
    {
        if (installation.UnreadableRepositories() is { Count: > 0 } unreadable)
        {
            throw new UnreadableReferencesException(unreadable);
        }
        var vaults = installation.ReadVaults();
        if (vaults.Where(item => item.Vault.Name == vault).Take(2).ToArray() is not [var own])
        {
            return null;
        }
        var impact = operation == VaultWritePolicies.RetireSource ? VaultContentOperations.Raw(vaults, vault, target)
            : VaultContentOperations.Page(vaults, vault, target);
        if (impact is null || installation.Repositories.FirstOrDefault(item => item.Root == own.Vault.RepositoryPath) is not { } repository)
        {
            return null;
        }
        return new(operation, vault, target, repository.Id, own.Commit, impact, operation == VaultWritePolicies.RenamePage
            ? VaultContentOperations.CountReferences(vaults, vault, target) : new Dictionary<string, int>());
    }

    /// <summary>Ejecuta lo que se confirmó. Si las referencias o los ficheros han cambiado desde que se abrió, el resultado
    /// es <see cref="VaultSyncWriteOutcome.Stale"/> y no se escribe nada.</summary>
    public Task<VaultSyncWriteResult> ExecuteAsync(OpenedOperation opened, string? newSlug, string? newFolder) =>
        installation.ExecuteAsync(opened.Repository, new(opened.Operation, opened.Vault, opened.Base, "")
        {
            Slug = opened.Operation == VaultWritePolicies.RetireSource ? null : opened.Target,
            Path = opened.Operation == VaultWritePolicies.RetireSource ? opened.Target : null,
            NewSlug = newSlug, NewFolder = newFolder
        }, opened.Impact.References, CancellationToken.None);
}

/// <summary>No se conocen todas las referencias entrantes: hay repositorios que no se pueden leer.</summary>
internal sealed class UnreadableReferencesException(IReadOnlyList<string> repositories)
    : InvalidOperationException(string.Join(", ", repositories));

/// <param name="Base">Commit del vault con el que se calcularon las referencias.</param>
/// <param name="Rewrites">Referencias entrantes que reescribiría un cambio de slug, por vault.</param>
internal sealed record OpenedOperation(string Operation, string Vault, string Target, string Repository, string Base,
    VaultImpact Impact, IReadOnlyDictionary<string, int> Rewrites)
{
    /// <summary>Lo que el propietario puede escribir para confirmar: el slug, o la cite-key o la ruta.</summary>
    public bool Confirms(string? text) => text?.Trim() is { Length: > 0 } typed &&
        (typed == Target || typed == Impact.CiteKey);
}

/// <summary>Abre los diálogos desde las vistas. Necesita el <c>ModalHost</c> del marco.</summary>
internal sealed class OperationLauncher(Phydelta.Ph4Blazor.ModalService modals, NavigationManager navigation,
    IStringLocalizer<OperationsTexts> text)
{
    public async Task RenameAsync(string vault, string slug)
    {
        if (await ShowAsync<RenameForm>("Rename_Title", new() { ["Vault"] = vault, ["Slug"] = slug }) is string renamed)
        {
            // Al mover, la dirección es la misma: hay que volver a leer la página.
            navigation.NavigateTo(ShellRoutes.VaultPage(vault, renamed), forceLoad: renamed == slug);
        }
    }

    public async Task DeleteAsync(string vault, string slug)
    {
        if (await RemoveAsync("Delete_Title", VaultWritePolicies.DeletePage, vault, slug))
        {
            navigation.NavigateTo(ShellRoutes.VaultIndex(vault));
        }
    }

    /// <returns>Si se ha retirado.</returns>
    public Task<bool> RetireAsync(string vault, string path) => RemoveAsync("Retire_Title", VaultWritePolicies.RetireSource, vault, path);

    private async Task<bool> RemoveAsync(string title, string operation, string vault, string target) =>
        await ShowAsync<RemoveForm>(title, new() { ["Vault"] = vault, ["Operation"] = operation, ["Target"] = target }) is not null;

    private async Task<object?> ShowAsync<TForm>(string title, Dictionary<string, object?> parameters) where TForm : IComponent
    {
        var result = await modals.ShowAsync<TForm>(parameters,
            new Phydelta.Ph4Blazor.ModalOptions { Title = text[title].Value, Centered = true });
        return result.Cancelled ? null : result.Data;
    }
}
