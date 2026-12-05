using System.Text;

namespace SBrain.Vault;

public sealed record VaultRevision(DiscoveredVault Vault, string Commit);

/// <summary>Valida el contenido de una operación contra su árbol Git candidato.</summary>
public static class VaultCandidateValidation
{
    public static IReadOnlyList<string> Validate(string repositoryPath, VaultSyncCommit operation,
        string candidateTree, IReadOnlyList<string> paths, IEnumerable<VaultRevision> revisions,
        IMermaidValidator? mermaid = null)
    {
        if (!SearchRevision.IsCommit(candidateTree))
        {
            throw new ArgumentException("Se requiere un identificador completo del árbol candidato.", nameof(candidateTree));
        }
        if (operation.Operation is not (VaultSyncOperation.WritePage or VaultSyncOperation.EditRules or
            VaultSyncOperation.Ingest or VaultSyncOperation.Query))
        {
            return ["No hay un validador registrado para esta operación."];
        }

        var git = new SourceGit(repositoryPath);
        var files = new VaultGitFiles(repositoryPath, git);
        var loader = new VaultLoader();
        var errors = new List<string>();
        var known = revisions.ToDictionary(revision => revision.Vault.Name, StringComparer.Ordinal);
        var candidateVault = LoadCandidateVault(operation.Vault);
        if (candidateVault is null)
        {
            return errors;
        }
        var localVaults = paths.Select(path => path.Split('/')[0]).Distinct(StringComparer.Ordinal);
        var candidates = new Dictionary<string, DiscoveredVault>(StringComparer.Ordinal) { [operation.Vault] = candidateVault };
        foreach (var name in localVaults.Where(name => name != operation.Vault))
        {
            if (LoadCandidateVault(name) is { } vault)
            {
                candidates.Add(name, vault);
            }
        }
        var effective = known.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
        foreach (var (name, vault) in candidates)
        {
            effective[name] = new(vault, candidateTree);
        }
        foreach (var (name, revision) in effective.ToArray())
        {
            if (revision.Vault.RepositoryPath == repositoryPath)
            {
                effective[name] = revision with { Commit = candidateTree };
            }
        }
        var commits = effective.ToDictionary(pair => pair.Key, pair => pair.Value.Commit, StringComparer.Ordinal);
        var catalogs = new Dictionary<string, SourceCatalog>(StringComparer.Ordinal);
        foreach (var path in paths)
        {
            var slash = path.IndexOf('/');
            if (slash <= 0 || !candidates.TryGetValue(path[..slash], out var vault))
            {
                errors.Add($"{path}: la ruta no pertenece a un vault válido.");
                continue;
            }
            var relative = path[(slash + 1)..];
            if (operation.Operation == VaultSyncOperation.EditRules && relative == VaultFiles.Marker)
            {
                continue; // Se validó al cargar el marcador del árbol candidato.
            }
            var bytes = files.Read(candidateTree, path);
            var set = operation.Operation is VaultSyncOperation.Ingest or VaultSyncOperation.Query;
            if (set && vault.Name != operation.Vault)
            {
                errors.Add($"{path}: el conjunto solo puede escribir en el vault '{operation.Vault}'.");
            }
            else if (bytes is null)
            {
                errors.Add($"{path}: la operación no puede eliminar este fichero.");
            }
            else if (operation.Operation == VaultSyncOperation.EditRules && relative == VaultFiles.Rules)
            {
                errors.AddRange(VaultRules.ValidateSpecific(bytes).Where(error => error.Code != "agents-md-too-long")
                    .Select(error => $"{path}: {error.Message}"));
            }
            else if (operation.Operation != VaultSyncOperation.EditRules && relative.StartsWith("wiki/", StringComparison.Ordinal))
            {
                try
                {
                    var pages = new VaultPages(vault, SourceExists, effective.Values.Select(item => item.Vault)
                        .Where(item => item.Name != vault.Name), mermaid, commits);
                    var author = operation.Actor == VaultSyncActor.Agent ? PageAuthor.Agent : PageAuthor.Owner;
                    var result = pages.PrepareUpdate(relative, PageDocument.Utf8.GetString(bytes), author);
                    errors.AddRange(result.Diagnostics.Where(error => error.Severity == PageDiagnosticSeverity.Error)
                        .Select(error => $"{path}: {error.Code}: {error.Message}"));
                }
                catch (DecoderFallbackException)
                {
                    errors.Add($"{path}: la página no está codificada en UTF-8 válido.");
                }
            }
            else if (operation.Operation == VaultSyncOperation.Ingest && SourcePaths.IsAsset(relative))
            {
                if (known.GetValueOrDefault(operation.Vault)?.Commit is not { } before || files.Read(before, path) is not null)
                {
                    errors.Add($"{path}: un ingest solo puede añadir ficheros nuevos a raw/assets/.");
                }
            }
            else
            {
                errors.Add($"{path}: el fichero queda fuera del ámbito de la operación.");
            }
        }
        if (operation.Operation is VaultSyncOperation.Ingest or VaultSyncOperation.Query)
        {
            errors.AddRange(VaultSetRules.Check(repositoryPath, operation, candidateVault, candidateTree, paths,
                known.GetValueOrDefault(operation.Vault)?.Commit, effective, commits, SourceExists, mermaid));
        }
        return errors;

        DiscoveredVault? LoadCandidateVault(string name)
        {
            var path = $"{name}/{VaultFiles.Marker}";
            if (!PageNames.IsValid(name, 64) || files.Read(candidateTree, path, out _) is not { } bytes)
            {
                errors.Add($"{path}: falta un marcador válido.");
                return null;
            }
            try
            {
                var marker = loader.LoadText(PageDocument.Utf8.GetString(bytes).TrimStart('\uFEFF'));
                errors.AddRange(marker.Errors.Select(error => $"{path}: {error.Path}: {error.Message}"));
                return marker.Config is { } config ? new(name, repositoryPath, Path.Combine(repositoryPath, name), config) : null;
            }
            catch (DecoderFallbackException)
            {
                errors.Add($"{path}: el marcador no está codificado en UTF-8 válido.");
                return null;
            }
        }

        bool SourceExists(string name, string key)
        {
            if (!catalogs.TryGetValue(name, out var catalog))
            {
                var revision = effective[name];
                var repository = new SourceRepository(revision.Vault.RepositoryPath);
                // Páginas y reglas no modifican raw; su historial se consulta en un commit.
                var commit = revision.Commit == candidateTree ? known.GetValueOrDefault(name)?.Commit : revision.Commit;
                if (commit is null)
                {
                    return false;
                }
                catalogs.Add(name, catalog = repository.ReadCatalog(revision.Vault, commit));
            }
            return catalog.Find(key) is not null;
        }
    }
}
