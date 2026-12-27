using System.Security.Cryptography;
using System.Text;

namespace SBrain.Vault;

public sealed partial class SourceRepository
{
    // El llamador serializa las mutaciones del clon, como para cualquier escritura del vault.
    public SourceRegistrationResult Register(
        DiscoveredVault vault, SourceRegistration request, SourcePublicationTarget? publication = null)
        => Register(vault, request, publication, null, null, null);

    internal SourceRegistrationResult Register(DiscoveredVault vault, SourceRegistration request,
        SourcePublicationTarget? publication, VaultSyncOptions? options, TimeProvider? time,
        Func<string, string, string, GitAuthor, DateTimeOffset, string>? commitPrepared, bool checkOnly = false,
        string? proposal = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Content);
        var vaultName = VaultPrefix(vault);
        if (publication is not null)
        {
            ValidatePublication(publication);
        }

        var catalog = ReadCatalog(vault);
        var errors = new List<SourceDiagnostic>();
        var originalName = request.OriginalName;
        if (originalName.Length == 0 || originalName.IndexOfAny(['/', '\\', '\0']) >= 0)
        {
            errors.Add(new("invalid-original-name", originalName, "El nombre original debe ser un nombre de fichero sin ruta."));
        }

        var extension = SourcePaths.Extension(originalName).ToLowerInvariant();
        var citeKey = request.CiteKey ?? SourcePaths.DeriveSlug(Path.GetFileNameWithoutExtension(originalName));
        var folders = request.Folder is null or "" ? [] : request.Folder.Split('/');
        var path = $"raw/{(folders.Length == 0 ? "" : string.Join('/', folders) + "/")}{citeKey}.{extension}";

        if (!SourcePaths.IsSlug(citeKey) || !SourcePaths.IsPortableSegment(citeKey))
        {
            errors.Add(new("invalid-source-name", path, "El nombre debe ser un slug portable de 1 a 80 caracteres."));
        }

        if (!SourcePaths.IsExtension(extension))
        {
            errors.Add(new("invalid-source-extension", path, "La extensión debe tener entre 1 y 10 letras ASCII minúsculas o dígitos."));
        }

        if (folders.Any(folder => !SourcePaths.IsPortableSegment(folder)) ||
            (folders.Length > 0 && folders[0].Equals("assets", StringComparison.OrdinalIgnoreCase)))
        {
            errors.Add(new("invalid-source-folder", path, "El destino debe ser una subcarpeta de raw/ distinta de raw/assets/."));
        }

        var note = request.IngestNote?.ReplaceLineEndings("\n").Trim();
        if (note is not null && (note.EnumerateRunes().Count() > 2000 || note.Contains('\0')))
        {
            errors.Add(new("invalid-ingest-note", path, "La nota no puede superar 2 000 caracteres ni contener un carácter nulo."));
        }

        if (catalog.Sources.Any(source => source.CiteKey == citeKey))
        {
            errors.Add(new("duplicate-source-name", path, "Ya existe una fuente con ese nombre en el vault.", citeKey));
        }

        using var staged = TemporaryStream();
        var (size, hash) = StageContent(request.Content, staged);
        if (size > _maxBytes)
        {
            errors.Add(new("source-too-large", path, $"El fichero supera el límite de {_maxBytes} bytes."));
        }

        var duplicate = catalog.Sources.Where(source => source.Sha256 == hash)
            .OrderBy(source => source.RegisteredAt).ThenBy(source => source.Path, StringComparer.Ordinal).FirstOrDefault();
        if (duplicate is not null)
        {
            errors.Add(new("duplicate-source-content", path, "Otra fuente del vault tiene el mismo contenido.", duplicate.CiteKey));
        }

        if (size < SourcePointer.MaxLength && size <= _maxBytes)
        {
            staged.Position = 0;
            var sample = new byte[(int)size];
            staged.ReadExactly(sample);
            if (SourcePointer.Parse(sample) is not null)
            {
                errors.Add(new("source-is-lfs-pointer", path, "Aporte el fichero original, no un puntero Git LFS."));
            }
        }

        if (catalog.Diagnostics.Any(diagnostic => diagnostic.Code == "lfs-attributes-missing"))
        {
            errors.Add(new("lfs-attributes-missing", AttributesPath, "Prepare y confirme las reglas Git LFS antes del registro."));
        }

        if (errors.Count > 0)
        {
            return new(null, null, null, errors.AsReadOnly());
        }

        var fullPath = $"{vaultName}/{path}";
        var destination = SafeWorkingPath(fullPath);
        if (File.Exists(destination) || Directory.Exists(destination) ||
            _git.Text("ls-files", "--stage", "-z", "--", fullPath).Length > 0 ||
            _git.Text("log", "-1", "--format=%H", catalog.Revision, "--", fullPath).Length > 0)
        {
            return new(null, null, null, [new("raw-immutable", path, "No se permite sobrescribir ni sustituir entradas de raw/.")]);
        }

        if (WasRetired(vaultName, citeKey, catalog.Revision))
        {
            return new(null, null, null, [new("raw-immutable", path,
                "Ese nombre fue el de una fuente retirada, y sus citas pasarían a apuntar a la nueva: use otro nombre.", citeKey)]);
        }

        var expectedLfs = !SourcePaths.IsText(extension);
        ValidateAttributes(fullPath, expectedLfs);
        if (checkOnly)
        {
            return new(new(vaultName, citeKey, path, extension, size, hash, expectedLfs,
                (time ?? TimeProvider.System).GetUtcNow(), note), null, null, []);
        }

        staged.Position = 0;
        var extracted = SourceTextExtractor.Extract(extension, staged);
        staged.Position = 0;
        var commit = CommitSource(fullPath, destination, staged, catalog.Revision, size, hash, expectedLfs, vault, path, citeKey, note,
                    request.AgentToken, options, time, commitPrepared, proposal);
        var history = FirstAddition(commit, fullPath);
        var source = new RegisteredSource(vaultName, citeKey, path, extension, size, hash, expectedLfs, history.Date,
            ReadNote(history.Message, vaultName, citeKey));

        if (publication is null)
        {
            return new(source, commit, extracted, []);
        }

        try
        {
            Publish(commit, publication);
            return new(source, commit, extracted, [], Published: true);
        }
        catch (SourceGitException error)
        {
            return new(source, commit, extracted, [], PublicationError: error.Message);
        }
    }

    /// <summary>Si una fuente ya eliminada del vault tenía esa cite-key, con cualquier carpeta o extensión (BIN-015).</summary>
    private bool WasRetired(string vault, string citeKey, string revision) =>
        _git.Text("log", "--diff-filter=D", "--no-renames", "--format=", "--name-only", "-z", revision, "--", $"{vault}/raw")
            .Split('\0', StringSplitOptions.RemoveEmptyEntries).Select(path => path.TrimStart('\n'))
            .Any(path => path.Length > vault.Length && !SourcePaths.IsAsset(path[(vault.Length + 1)..]) &&
                Path.GetFileNameWithoutExtension(path) == citeKey);

    private (long Size, string Hash) StageContent(Stream content, Stream staged)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[81920];
        long size = 0;
        int count;
        while ((count = content.Read(buffer)) != 0)
        {
            hash.AppendData(buffer.AsSpan(0, count));
            var write = (int)Math.Min(count, Math.Max(0, _maxBytes - size));
            staged.Write(buffer.AsSpan(0, write));
            size = checked(size + count);
        }

        return (size, Convert.ToHexStringLower(hash.GetHashAndReset()));
    }

    private string CommitSource(string relativePath, string destination, Stream staged, string revision,
        long size, string hash, bool expectedLfs, DiscoveredVault vault, string path, string citeKey, string? note,
                string? agentToken, VaultSyncOptions? options, TimeProvider? time, Func<string, string, string, GitAuthor, DateTimeOffset, string>? commitPrepared, string? proposal)
    {
        if (Head() != revision)
        {
            throw new IOException("La revisión del repositorio cambió durante el registro.");
        }

        var files = new VaultGitFiles(_root, _git);
        var currentVault = files.WithConfig(vault, revision);
        var date = (time ?? TimeProvider.System).GetLocalNow();
        var log = files.State(revision, $"{vault.Name}/{VaultFiles.Log}");
        var changes = new List<VaultGitFiles.Change>
        {
            new(log, VaultLog.Append(currentVault, log.Committed, DateOnly.FromDateTime(date.DateTime),
                VaultLogOperation.Register, path, new Dictionary<string, string> { ["source"] = citeKey }))
        };
        var index = files.State(revision, $"{vault.Name}/{VaultFiles.Index}");
        var generated = VaultIndex.Generate(currentVault, files.Wiki(revision, vault.Name));
        if (!VaultGitFiles.Same(index.Committed, generated) || !VaultGitFiles.Same(index.Working, generated))
        {
            changes.Add(new(index, generated));
        }

        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        var created = false;
        var committed = false;
        try
        {
            using (var file = new FileStream(destination, FileMode.CreateNew))
            {
                created = true;
                staged.CopyTo(file);
            }

            _git.Run(["add", "--", relativePath]);
            var oid = _git.Text("rev-parse", "--verify", $":{relativePath}").Trim();
            var blobSize = _git.Text("cat-file", "-s", oid).Trim();
            var blob = new TreeEntry(relativePath, "100644", oid, long.Parse(blobSize, System.Globalization.CultureInfo.InvariantCulture));
            if (Identify(blob, emptyLfs: expectedLfs) != new ContentIdentity(hash, size, expectedLfs))
            {
                throw new IOException($"Git no preparó '{relativePath}' byte a byte con el almacenamiento previsto.");
            }

            var operation = new VaultSyncCommit(VaultSyncOperation.RegisterSource, vault.Name, Body: note, Source: citeKey,
                Actor: agentToken is null ? VaultSyncActor.Owner : VaultSyncActor.Agent, Token: agentToken,
                Proposal: proposal);
            var author = VaultCommitMessage.Author(operation, options ?? new("local", "main")) with { Date = date };
            var commit = files.Commit(revision, VaultCommitMessage.Format(operation), changes, relativePath, date, author, commitPrepared);
            committed = true;
            return commit;
        }
        catch (Exception error) when (created && !committed && error is IOException or UnauthorizedAccessException)
        {
            try
            {
                _git.Run(["reset", "--quiet", revision, "--", relativePath]);
                File.Delete(destination);
            }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException)
            {
                throw new IOException($"No se pudo revertir el registro fallido de '{relativePath}'.",
                    new AggregateException(error, cleanup));
            }

            throw;
        }
    }

    private void ValidateAttributes(string path, bool expectedLfs)
    {
        var attributes = _git.Text("check-attr", "-z", "filter", "text", "working-tree-encoding", "ident", "--", path).Split('\0');
        if (attributes.Length != 13 || attributes[2] != (expectedLfs ? "lfs" : "unspecified") ||
            attributes[5] != "unset" || attributes[8] != "unspecified" || attributes[11] != "unspecified")
        {
            throw new IOException($"Los atributos Git efectivos de '{path}' no preservan los bytes o el almacenamiento requerido.");
        }
    }

    private void ValidatePublication(SourcePublicationTarget target)
    {
        if (target.Remote.Length == 0 || target.Remote.StartsWith('-') ||
            !_git.Text("remote").Split('\n', StringSplitOptions.TrimEntries).Contains(target.Remote, StringComparer.Ordinal))
        {
            throw new ArgumentException("Indique un remoto de Git configurado.", nameof(target));
        }

        _git.Run(["check-ref-format", $"refs/heads/{target.Branch}"]);
    }

    private void Publish(string commit, SourcePublicationTarget target)
    {
        _git.Run(["lfs", "push", target.Remote, commit]);
        _git.Run(["push", target.Remote, $"{commit}:refs/heads/{target.Branch}"]);
    }
}
