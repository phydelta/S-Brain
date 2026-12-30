using System.Globalization;
using Markdig.Syntax;

namespace SBrain.Vault;

internal sealed class LintEvaluation(LintClone[] clones, IReadOnlyList<LintFinding> previous,
    IMermaidValidator? mermaid, long rawMaxBytes)
{
    private readonly LintFindings _findings = new(previous);
    private readonly Dictionary<string, Scope> _vaults = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SourceCatalog> _sources = new(StringComparer.Ordinal);
    private readonly HashSet<string> _unknownSources = new(StringComparer.Ordinal);
    private readonly HashSet<string> _unknownNames = new(StringComparer.Ordinal);

    internal IReadOnlyList<LintFinding> Evaluate()
    {
        var discovered = clones.SelectMany(InspectStructure).ToArray();
        foreach (var names in discovered.GroupBy(scope => scope.Vault.Name, StringComparer.Ordinal))
        {
            if (names.Count() == 1)
            {
                var scope = names.First();
                _vaults.Add(scope.Vault.Name, scope);
            }
            else
            {
                var ids = names.Select(scope => scope.Content.Repository.Id).Order(StringComparer.Ordinal).ToArray();
                _findings.Add(names.First().Content, null, "vault-duplicate", null, names.Key, details: new Dictionary<string, string>
                {
                    ["vault"] = names.Key, ["repos"] = string.Join(", ", ids)
                });
                _unknownNames.Add(names.Key);
            }
        }

        foreach (var clone in clones)
        {
            InspectRaw(clone, _vaults.Values.Where(scope => scope.Content == clone).ToArray());
        }
        if (_vaults.Count > 0)
        {
            var graph = new VaultPages(_vaults.Values.First().Vault,
                (vault, key) => _sources.GetValueOrDefault(vault)?.Find(key) is not null,
                _vaults.Values.Skip(1).Select(scope => scope.Vault), mermaid).InspectReferenceGraph();
            InspectPages(graph);
            InspectHomes(graph);
            InspectSources(graph);
        }
        ApplyExceptions();
        return _findings.Ordered();
    }

    private void ApplyExceptions()
    {
        foreach (var scope in _vaults.Values)
        {
            foreach (var exception in _findings.Accept(scope.Vault.Name, scope.Vault.Config.Lint?.Exceptions ?? []))
            {
                var details = new Dictionary<string, string>
                {
                    ["rule"] = exception.Rule, ["path"] = exception.Path, ["reason"] = exception.Reason
                };
                if (exception.Item is { } item)
                {
                    details["item"] = item;
                }
                scope.Add(_findings, "unused-exception", "vault.yaml",
                    string.Join('\n', exception.Rule, exception.Path, exception.Item), details: details);
            }
        }
    }

    private IEnumerable<Scope> InspectStructure(LintClone clone)
    {
        var structure = new VaultStructureInspector().InspectRepository(clone.Repository.Root);
        var scopes = structure.Vaults.ToDictionary(vault => vault.FolderPath, vault => new Scope(clone, vault.Vault),
            StringComparer.Ordinal);
        foreach (var knownVault in clone.Repository.KnownVaults ?? [])
        {
            if (!PageNames.IsValid(knownVault, 64))
            {
                throw new IOException($"Nombre de vault configurado no válido: '{knownVault}'.");
            }
            var marker = $"{knownVault}/vault.yaml";
            if (!File.Exists(VaultFiles.SafePath(clone.Repository.Root, marker)))
            {
                _findings.Add(clone, null, "required-file-missing", marker, details: Detail("vault", knownVault));
                _unknownNames.Add(knownVault);
            }
        }
        foreach (var diagnostic in structure.Diagnostics)
        {
            var scope = scopes.GetValueOrDefault(diagnostic.Folder);
            if (diagnostic.Rule == "REPO-014")
            {
                throw new IOException(diagnostic.Message);
            }
            if (diagnostic.Rule is "REPO-015" or "REPO-019")
            {
                var folder = Path.GetFileName(diagnostic.Folder);
                _unknownNames.Add(folder);
                var path = $"{folder}/vault.yaml";
                if (diagnostic.Code is "read_error" or "invalid_encoding")
                {
                    _findings.Failed(clone, null, "vault-invalid", path, diagnostic.Message);
                }
                else
                {
                    _findings.Add(clone, null, "vault-invalid", path, diagnostic.Path + ":" + diagnostic.Code,
                        details: Detail("reason", diagnostic.Message));
                }
                continue;
            }
            if (diagnostic.Code == "check-failed")
            {
                foreach (var rule in LintCatalog.Rules.Where(rule => rule.Origin.Split(", ").Contains(diagnostic.Rule)))
                {
                    _findings.Failed(clone, scope?.Vault, rule.Id, diagnostic.Path, diagnostic.Message, tree: diagnostic.Path == "schema");
                }
                if (diagnostic.Rule == "SCH-001")
                {
                    _findings.Failed(clone, scope?.Vault, "agents-md-too-long", diagnostic.Path, diagnostic.Message);
                }
            }
            else if (LintCatalog.ById.ContainsKey(diagnostic.Code))
            {
                _findings.Add(clone, scope?.Vault, diagnostic.Code, diagnostic.Path);
                if (scope is not null && diagnostic.Code == "agents-md-invalid")
                {
                    try
                    {
                        var content = VaultFiles.Read(scope.Vault.FolderPath, VaultFiles.Rules) ??
                            throw new IOException("Ya no se puede leer schema/AGENTS.md.");
                        if (PageDocument.Utf8.GetString(content).EnumerateRunes().Count() > 16_000)
                        {
                            scope.Add(_findings, "agents-md-too-long", VaultFiles.Rules);
                        }
                    }
                    catch (Exception error) when (DeterministicLint.IsOperational(error) || error is System.Text.DecoderFallbackException)
                    {
                        scope.Failed(_findings, "agents-md-too-long", VaultFiles.Rules, error.Message);
                    }
                }
            }
        }
        return scopes.Values;
    }

    private void InspectRaw(LintClone clone, Scope[] scopes)
    {
        var rules = new[] { "invalid-name", "lfs-missing", "lfs-unexpected", "raw-modified", "raw-too-large" };
        SourceRepository repository;
        try
        {
            repository = SourceRepository.OpenForInspection(clone.Repository.Root, rawMaxBytes);
        }
        catch (Exception error) when (DeterministicLint.IsOperational(error))
        {
            _findings.Failed(clone, null, "lfs-unexpected", null, error.Message, tree: true);
            foreach (var scope in scopes)
            {
                FailedRaw(scope, error.Message);
            }
            return;
        }

        try
        {
            foreach (var diagnostic in repository.InspectUnexpectedLfs())
            {
                _findings.Add(clone, null, diagnostic.Code, diagnostic.Path);
            }
        }
        catch (Exception error) when (DeterministicLint.IsOperational(error))
        {
            _findings.Failed(clone, null, "lfs-unexpected", null, error.Message, tree: true);
        }

        foreach (var scope in scopes)
        {
            try
            {
                var catalog = repository.ReadCatalog(scope.Vault);
                _sources.Add(scope.Vault.Name, catalog);
                foreach (var diagnostic in catalog.Diagnostics)
                {
                    var rule = diagnostic.Code switch
                    {
                        "invalid-source-name" or "duplicate-source-name" => "invalid-name",
                        "source-too-large" => "raw-too-large",
                        "invalid-raw-entry" => "file-not-allowed",
                        "raw-modified" or "lfs-missing" or "lfs-unexpected" => diagnostic.Code,
                        _ => null // Los atributos se comprueban en el repositorio; el contenido duplicado no es regla de lint.
                    };
                    if (rule is not null)
                    {
                        _findings.Add(clone, scope.Vault, rule, diagnostic.Path, details: Detail("reason", diagnostic.Message));
                    }
                }
            }
            catch (Exception error) when (DeterministicLint.IsOperational(error))
            {
                FailedRaw(scope, error.Message);
            }
        }

        void FailedRaw(Scope scope, string message)
        {
            _unknownSources.Add(scope.Vault.Name);
            foreach (var rule in rules.Concat(["source-pending", "source-without-text", "duplicate-source-page"]))
            {
                scope.Failed(_findings, rule, "raw", message, tree: true);
            }
        }
    }

    private void InspectPages(ReferenceGraph graph)
    {
        var evidence = new Dictionary<(string Vault, string Path), PageDocument>();
        var unavailable = graph.Diagnostics.Where(item => item.Diagnostic.Code is "scan_error" or "read_error" or "invalid_encoding")
            .ToArray();
        foreach (var (name, diagnostic) in graph.Diagnostics)
        {
            var scope = _vaults[name];
            var path = diagnostic.PagePath;
            switch (diagnostic.Code)
            {
                case "linked_entry":
                    scope.Add(_findings, "file-not-allowed", path);
                    break;
                case "invalid_extension":
                    scope.Add(_findings, path.EndsWith(".md", StringComparison.OrdinalIgnoreCase) ? "invalid-name" : "file-not-allowed", path);
                    break;
                case "invalid_folder":
                case "invalid_slug":
                    scope.Add(_findings, "invalid-name", path);
                    break;
                case "duplicate_slug":
                    scope.Add(_findings, "duplicate-slug", path);
                    break;
                case "scan_error":
                case "read_error":
                case "invalid_encoding":
                    foreach (var rule in PageChecks)
                    {
                        scope.Failed(_findings, rule, path, diagnostic.Message, tree: diagnostic.Code == "scan_error");
                    }
                    break;
                case "mermaid-invalid":
                case "mermaid-too-large":
                case "mermaid-timeout":
                case "check-failed":
                    var document = Document(scope, path);
                    var block = document.ReferenceBody.Descendants<FencedCodeBlock>().Where(item => item.Info == "mermaid")
                        .TakeWhile(item => item.Line + document.BodyStartLine < diagnostic.Line).Count() + 1;
                    var element = block.ToString(CultureInfo.InvariantCulture);
                    if (diagnostic.Code is "mermaid-timeout" or "check-failed")
                    {
                        scope.Failed(_findings, "mermaid-invalid", path, diagnostic.Message, element, diagnostic.Line);
                    }
                    else
                    {
                        scope.Add(_findings, "mermaid-invalid", path, element, diagnostic.Line,
                            new Dictionary<string, string> { ["element"] = element, ["reason"] = diagnostic.Message });
                    }
                    break;
                case "diagram-without-block":
                case "diagram-without-description":
                    scope.Add(_findings, diagnostic.Code, path);
                    break;
                case "missing_reference":
                case "ambiguous_reference":
                case "reference_read_error":
                case "link-syntax-invalid":
                case "ambiguous-reference":
                case "broken-link":
                case "broken-section":
                case "broken-citation":
                case "broken-image":
                    break; // Se comprueban con el destino y la posición del grafo.
                default:
                    var key = diagnostic.FieldPath.Split('[')[0] + ":" + diagnostic.Code;
                    scope.Add(_findings, "frontmatter-invalid", path, key, diagnostic.Line,
                        new Dictionary<string, string> { ["field"] = diagnostic.FieldPath, ["reason"] = diagnostic.Message });
                    break;
            }
        }

        foreach (var reference in graph.BrokenReferences.Where(reference => reference.State != ReferenceState.SelfReference))
        {
            var scope = _vaults[reference.From.Vault];
            var target = $"{reference.TargetVault}:{reference.Target}" + (reference.Section is { } section ? "#" + section : "");
            var rule = reference.State switch
            {
                ReferenceState.InvalidSyntax => "link-syntax-invalid",
                ReferenceState.Ambiguous => "ambiguous-reference",
                ReferenceState.MissingSection => "broken-section",
                _ => reference.Kind switch
                {
                    ReferenceKind.Wikilink => "broken-link",
                    ReferenceKind.BasedOn => "broken-based-on",
                    ReferenceKind.Embed => "broken-image",
                    _ => "broken-citation"
                }
            };
            if (reference.State == ReferenceState.InvalidSyntax)
            {
                var doc = Document(scope, reference.From.Path);
                var line = doc.Body.Split('\n')[reference.Position.Line - doc.BodyStartLine].AsSpan();
                var text = line[Math.Min(reference.Position.Column - 1, line.Length)..].Trim();
                var end = text.IndexOf("]]", StringComparison.Ordinal);
                target = (end < 0 ? text : text[..(end + 2)]).ToString();
            }
            if (Unknown(reference))
            {
                scope.Failed(_findings, rule, reference.From.Path, "No se pudo inspeccionar el destino.", target, reference.Position.Line);
            }
            else
            {
                scope.Add(_findings, rule, reference.From.Path, target, reference.Position.Line, Detail("element", target));
            }
        }

        var outgoing = graph.References.ToLookup(reference => reference.From);
        foreach (var page in graph.Pages)
        {
            var scope = _vaults[page.Vault];
            var frontmatter = outgoing[page].Where(reference => reference.Kind is ReferenceKind.Source or ReferenceKind.Sources or ReferenceKind.BasedOn);
            if (!frontmatter.Any(reference => reference.State == ReferenceState.Resolved))
            {
                if (frontmatter.Any(Unknown))
                {
                    scope.Failed(_findings, "page-without-source", page.Path, "No se pudo resolver alguna referencia del frontmatter.");
                }
                else
                {
                    scope.Add(_findings, "page-without-source", page.Path);
                }
            }
            if (!graph.Backlinks(page).Any(from => from != page))
            {
                if (unavailable.Length > 0 || _unknownNames.Count > 0)
                {
                    scope.Failed(_findings, "orphan-page", page.Path, "No se conocen todos los enlaces entrantes.");
                }
                else
                {
                    scope.Add(_findings, "orphan-page", page.Path);
                }
            }
        }

        bool Unknown(VaultReference reference) => reference.State == ReferenceState.Unreadable ||
            _unknownNames.Contains(reference.TargetVault) ||
            reference.Kind is ReferenceKind.Source or ReferenceKind.Sources or ReferenceKind.Citation &&
            _unknownSources.Contains(reference.TargetVault);

        PageDocument Document(Scope scope, string path)
        {
            var key = (scope.Vault.Name, path);
            if (!evidence.TryGetValue(key, out var document))
            {
                var bytes = VaultFiles.Read(scope.Vault.FolderPath, path) ??
                    throw new IOException($"Ya no se puede leer '{path}' para identificar el hallazgo.");
                document = PageDocument.Parse(path, PageDocument.Utf8.GetString(bytes), scope.Vault.Name);
                evidence.Add(key, document);
            }
            return document;
        }
    }

    /// <summary>La página de entrada debe ser exactamente una del vault (LINT-036). Una que existe pero no se puede leer
    /// también cuenta.</summary>
    private void InspectHomes(ReferenceGraph graph)
    {
        foreach (var scope in _vaults.Values)
        {
            if (scope.Vault.Config.Home is not { } home)
            {
                continue;
            }
            var problems = graph.Diagnostics.Where(item => item.Vault == scope.Vault.Name).Select(item => item.Diagnostic).ToArray();
            var pages = graph.Pages.Where(page => page.Vault == scope.Vault.Name && page.Slug == home).Select(page => page.Path)
                .Concat(problems.Where(item => item.Code is "read_error" or "invalid_encoding" &&
                    item.PagePath.EndsWith($"/{home}.md", StringComparison.Ordinal)).Select(item => item.PagePath))
                .Distinct(StringComparer.Ordinal).Count();
            if (pages == 0 && problems.FirstOrDefault(item => item.Code == "scan_error") is { } unknown)
            {
                scope.Failed(_findings, "broken-home", VaultFiles.Marker, unknown.Message, home);
            }
            else if (pages != 1)
            {
                scope.Add(_findings, "broken-home", VaultFiles.Marker, home, details: Detail("element", home));
            }
        }
    }

    private void InspectSources(ReferenceGraph graph)
    {
        var summaries = graph.SourceEvidence.Where(item => item.SummaryOf is not null).ToLookup(item => item.SummaryOf);
        var lfsDirectories = new Dictionary<LintClone, string>();
        foreach (var (name, catalog) in _sources)
        {
            var scope = _vaults[name];
            foreach (var source in catalog.Sources.Where(source => catalog.Find(source.CiteKey) is not null))
            {
                var forSource = summaries[new SourceReference(name, source.CiteKey)].ToArray();
                if (forSource.Length == 0)
                {
                    scope.Add(_findings, "source-pending", source.Path);
                }
                else if (forSource.Length > 1)
                {
                    scope.Add(_findings, "duplicate-source-page", source.Path, details: Detail("pages",
                        string.Join(", ", forSource.Select(item => item.PageSlug).Order(StringComparer.Ordinal))));
                }

                try
                {
                    using var content = LocalSource(scope, source);
                    var text = SourceTextExtractor.Extract(source.Extension, content);
                    if (!text.HasText)
                    {
                        scope.Add(_findings, "source-without-text", source.Path, details: Detail("reason", text.NoTextReason!));
                    }
                }
                catch (Exception error) when (DeterministicLint.IsOperational(error))
                {
                    scope.Failed(_findings, "source-without-text", source.Path, error.Message);
                }
            }
        }

        Stream LocalSource(Scope scope, RegisteredSource source)
        {
            if (!SourcePaths.IsText(source.Extension) && source.Extension is not ("pdf" or "docx") || source.Size == 0)
            {
                return Stream.Null;
            }
            if (!source.UsesLfs)
            {
                return new MemoryStream(scope.Content.Git.Bytes(["cat-file", "blob",
                    $"{scope.Content.Commit}:{scope.Vault.Name}/{source.Path}"]), writable: false);
            }
            if (!lfsDirectories.TryGetValue(scope.Content, out var directory))
            {
                const string prefix = "LocalMediaDir=";
                var line = scope.Content.Git.Text("lfs", "env").Split('\n')
                    .FirstOrDefault(item => item.StartsWith(prefix, StringComparison.Ordinal)) ??
                    throw new IOException("Git LFS no indicó su almacén local de objetos.");
                directory = line[prefix.Length..].TrimEnd('\r');
                lfsDirectories.Add(scope.Content, directory);
            }
            var hash = source.Sha256;
            var stream = File.OpenRead(VaultFiles.SafePath(directory, $"{hash[..2]}/{hash[2..4]}/{hash}"));
            try
            {
                if (stream.Length != source.Size || SourceHash.Compute(stream) != hash)
                {
                    throw new IOException("El objeto local de Git LFS no coincide con su puntero.");
                }
                stream.Position = 0;
                return stream;
            }
            catch
            {
                stream.Dispose();
                throw;
            }
        }
    }

    private static IReadOnlyDictionary<string, string> Detail(string name, string value) =>
        new Dictionary<string, string> { [name] = value };

    private static readonly string[] PageChecks =
    [
        "frontmatter-invalid", "link-syntax-invalid", "broken-link", "broken-section", "broken-based-on", "broken-citation",
        "broken-image", "ambiguous-reference", "page-without-source", "diagram-without-block", "diagram-without-description",
        "mermaid-invalid"
    ];

    private sealed record Scope(LintClone Content, DiscoveredVault Vault)
    {
        internal void Add(LintFindings findings, string rule, string path, string? element = null, int? line = null,
            IReadOnlyDictionary<string, string>? details = null) => findings.Add(Content, Vault, rule, path, element, line, details);

        internal void Failed(LintFindings findings, string rule, string path, string reason, string? element = null,
            int? line = null, bool tree = false) => findings.Failed(Content, Vault, rule, path, reason, element, line, tree);
    }
}
