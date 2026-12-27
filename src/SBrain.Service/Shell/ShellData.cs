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

/// <summary>Búsqueda de la caja global sobre los índices de la instalación (UI-026).</summary>
internal sealed class ShellSearch(VaultInstallation installation) : IShellSearch
{
    public ShellSearchOutcome Search(string query, string? vault, int limit)
    {
        var result = installation.Search(new VaultSearchRequest(query, vault is null ? null : [vault], Limit: limit), count: false);
        return new(result.Results, result.Error?.Code);
    }
}
