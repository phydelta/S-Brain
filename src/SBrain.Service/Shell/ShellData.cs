using SBrain.Vault;

namespace SBrain.Service;

/// <summary>Datos del marco común leídos de la instalación (UI-002).</summary>
internal sealed class ShellData(VaultInstallation installation, ServiceContent content) : IShellData
{
    public IReadOnlyList<ShellVault> Vaults()
    {
        var vaults = content.Read().Vaults
            .Select(revision => new ShellVault(revision.Vault.Name, revision.Vault.Config.Title ?? revision.Vault.Name)).ToList();
        // De un repositorio no disponible no se conocen sus vaults: se muestra el repositorio con su motivo.
        foreach (var repository in installation.Repositories)
        {
            var derived = repository.ReadRevision();
            if (derived is null || derived.Error is not null)
            {
                vaults.Add(new(repository.Id, repository.Id, false, repository.Failure?.Error ?? derived?.Error));
            }
        }
        return vaults;
    }

    public ShellCounters Counters() => new(PendingProposals: installation.Proposals.CountPending(), OpenConflicts: installation.Repositories
        .Sum(repository => repository.Writer?.ListConflicts(true).Count ?? 0));
}

/// <summary>Datos de la navegación de un vault, sobre la misma instantánea de contenido que las vistas. Un fallo de lectura se
/// registra y deja la navegación sin esos datos: el marco debe seguir en pie en las vistas que sirven para diagnosticarlo.</summary>
internal sealed class VaultNavigationData(VaultInstallation installation, ServiceContent content, ConflictDesk conflicts, LintDesk lint,
    ILogger<VaultNavigationData> logger) : IVaultNavigation
{
    public VaultPending? Pending(string vault) => Read<VaultPending?>(vault, () =>
    {
        var snapshot = content.Read();
        if (snapshot.Find(vault) is not { } target)
        {
            return null;
        }
        var findings = LintListing.Counts(lint.All(), vault);
        return new(VaultOverview.Unreviewed(snapshot, target), installation.Proposals.CountPending(vault),
            conflicts.List(false).Count(row => row.Conflict.Vault == vault),
            findings.GetValueOrDefault("error") + findings.GetValueOrDefault("warning"));
    }, null);

    public IReadOnlyList<CatalogNode> Tree(string vault) => Read<IReadOnlyList<CatalogNode>>(vault, () =>
    {
        var snapshot = content.Read();
        return snapshot.Find(vault) is { } target ? snapshot.Tree(target) : [];
    }, []);

    private T Read<T>(string vault, Func<T> read, T fallback)
    {
        try
        {
            return read();
        }
        catch (Exception error)
        {
            logger.LogWarning("No se pudieron leer los datos de navegación del vault «{Vault}» ({ErrorType}).", vault, error.GetType().Name);
            return fallback;
        }
    }
}

/// <summary>Búsqueda de la caja global sobre los índices de la instalación (UI-026).</summary>
internal sealed class ShellSearch(VaultInstallation installation) : IShellSearch
{
    public ShellSearchOutcome Search(string query, string? vault, int limit)
    {
        var result = installation.Search(new VaultSearchRequest(query, vault is null ? null : [vault], Limit: limit), count: false);
        return new(result.Results, result.Error?.Code);
    }
}
