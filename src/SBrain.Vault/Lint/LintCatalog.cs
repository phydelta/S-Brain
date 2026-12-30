namespace SBrain.Vault;

public static class LintCatalog
{
    public static IReadOnlyList<LintRule> Rules { get; } = Array.AsReadOnly<LintRule>(
    [
        Error("vault-invalid", "repository", "REPO-019", "Marcador o nombre de vault no válido.", "Invalid vault marker or name."),
        Error("vault-duplicate", "installation", "REPO-020", "Nombre de vault repetido en varios repositorios.", "Duplicate vault name across repositories."),
        Error("gitignore-missing", "repository", "VAULT-005", "Falta el patrón .kb/ en .gitignore.", "The .kb/ pattern is missing from .gitignore."),
        Error("gitattributes-missing", "repository", "BIN-005", "Faltan las reglas Git LFS en .gitattributes.", "Git LFS rules are missing from .gitattributes."),
        Error("required-file-missing", "vault", "VAULT-001", "Falta un fichero obligatorio.", "A required file is missing."),
        Warning("unexpected-entry", "file", "VAULT-002", "Entrada no prevista en la raíz del vault.", "Unexpected entry at the vault root."),
        Warning("index-stale", "vault", "IDX-009", "El índice visible no coincide con el catálogo.", "The visible index does not match the catalog."),
        Warning("log-invalid", "file", "IDX-026", "El registro no cumple la gramática.", "The log does not follow its grammar."),
        Error("file-not-allowed", "file", "VAULT-010, SCH-015", "Fichero no permitido.", "File not allowed."),
        Error("invalid-name", "file", "VAULT-011, VAULT-015, VAULT-016, VAULT-021", "Nombre o extensión no válidos.", "Invalid name or extension."),
        Error("duplicate-slug", "page", "VAULT-016", "Slug de página repetido.", "Duplicate page slug."),
        Error("agents-md-invalid", "file", "SCH-001, SCH-009", "AGENTS.md no es válido.", "Invalid AGENTS.md."),
        Warning("agents-md-too-long", "file", "SCH-020", "AGENTS.md supera los 16 000 caracteres.", "AGENTS.md exceeds 16,000 characters."),
        Error("frontmatter-invalid", "page", "FM-006", "Frontmatter ausente o no válido.", "Missing or invalid frontmatter."),
        Error("link-syntax-invalid", "page", "LNK-013", "Sintaxis de wikilink o embed no válida.", "Invalid wikilink or embed syntax."),
        Warning("broken-link", "page", "LNK-014, LNK-017", "El destino del wikilink no existe.", "The wikilink target does not exist."),
        Warning("broken-section", "page", "LNK-007, LNK-017", "La sección enlazada no existe.", "The linked section does not exist."),
        Error("broken-based-on", "page", "FM-013, LNK-017", "No existe el destino de based_on.", "The based_on target does not exist."),
        Error("broken-citation", "page", "FM-013, LNK-012, LNK-017", "La fuente citada no existe.", "The cited source does not exist."),
        Error("broken-image", "page", "LNK-012, LNK-017", "La imagen embebida no existe.", "The embedded image does not exist."),
        Error("ambiguous-reference", "page", "VAULT-016, LNK-017", "La referencia es ambigua.", "The reference is ambiguous."),
        Warning("orphan-page", "page", "ALC-025, LNK-015", "Página sin enlaces entrantes.", "Page has no incoming links."),
        Warning("broken-home", "vault", "REPO-023, LINT-036", "La página de entrada declarada en home no existe o su slug está repetido.", "The home page declared in vault.yaml does not exist or its slug is duplicated."),
        Info("page-without-source", "page", "FM-015", "Página sin referencias válidas en el frontmatter.", "Page has no valid frontmatter references."),
        Warning("duplicate-source-page", "source", "FM-017", "Varias páginas resumen la misma fuente.", "Multiple pages summarize the same source."),
        Error("diagram-without-block", "page", "DIAG-003", "La página de diagrama no contiene un bloque Mermaid.", "The diagram page has no Mermaid block."),
        Warning("diagram-without-description", "page", "DIAG-005", "La página de diagrama no contiene un párrafo descriptivo.", "The diagram page has no descriptive paragraph."),
        Error("mermaid-invalid", "page", "DIAG-013, DIAG-014", "El bloque Mermaid no es válido.", "Invalid Mermaid block."),
        Info("source-pending", "source", "ING-017", "Fuente pendiente de ingerir.", "Source is awaiting ingestion."),
        Info("source-without-text", "source", "ING-013", "No se obtiene texto de la fuente.", "No text could be extracted from the source."),
        Error("raw-modified", "file", "VAULT-024", "El contenido de raw/ cambió desde que se añadió.", "The contents of raw/ changed after addition."),
        Error("lfs-missing", "file", "BIN-001, BIN-013", "El fichero debe almacenarse en Git LFS.", "The file must be stored in Git LFS."),
        Error("lfs-unexpected", "file", "BIN-002, BIN-003, BIN-013", "El fichero no debe almacenarse en Git LFS.", "The file must not be stored in Git LFS."),
        Warning("raw-too-large", "file", "BIN-011", "El fichero supera el límite de tamaño.", "The file exceeds the size limit."),
        Warning("check-failed", "rule", "DIAG-011, LINT-013", "No se pudo evaluar la regla.", "The rule could not be evaluated."),
        Info("unused-exception", "vault", "LINT-020", "La excepción no corresponde a ningún hallazgo.", "The exception does not match any finding.")
    ]);

    /// <summary>Reglas que ejecuta el agente (§7.3.2). El sistema solo registra sus hallazgos (LINT-021).</summary>
    public static IReadOnlyList<LintRule> SemanticRules { get; } = Array.AsReadOnly<LintRule>(
    [
        Warning("contradiction", "pages", "LINT-002", "Dos páginas afirman cosas incompatibles.", "Two pages make incompatible claims."),
        Warning("stale-claim", "page", "LINT-002", "Una afirmación ha quedado superada por una fuente posterior.", "A claim has been superseded by a later source."),
        Info("missing-concept-page", "pages", "LINT-002", "Un concepto recurrente no tiene página propia.", "A recurring concept has no page of its own."),
        Warning("citation-mismatch", "page", "LINT-031", "La cita no corresponde al texto de la fuente.", "The citation does not match the source text."),
        Info("duplicate-synthesis", "pages", "LINT-002", "Varias páginas responden a la misma pregunta.", "Several pages answer the same question."),
        Info("rules-drift", "page", "LINT-002", "La página no sigue las reglas específicas del vault.", "The page does not follow the vault's specific rules.")
    ]);

    /// <summary>Si una regla admite excepciones en <c>vault.yaml</c> (LINT-018).</summary>
    public static bool AllowsException(string rule) => ById.TryGetValue(rule, out var definition) &&
        definition.Severity != "error" && rule is not ("check-failed" or "unused-exception");

    internal static IReadOnlyDictionary<string, LintRule> ById { get; } = Rules.ToDictionary(rule => rule.Id, StringComparer.Ordinal);

    private static LintRule Error(string id, string kind, string origin, string es, string en) => new(id, "error", kind, origin, es, en);
    private static LintRule Warning(string id, string kind, string origin, string es, string en) => new(id, "warning", kind, origin, es, en);
    private static LintRule Info(string id, string kind, string origin, string es, string en) => new(id, "info", kind, origin, es, en);
}
