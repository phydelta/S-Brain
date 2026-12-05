using System.Text;

namespace SBrain.Vault;

public sealed record VaultRulesDiagnostic(string Code, string Message);

public static class VaultRules
{
    private static readonly string[] Operations =
    [
        "write_page", "ingest", "archive", "register_source", "rename_page", "delete_page", "retire_source"
    ];

    internal static byte[] Initial(DiscoveredVault vault) => PageDocument.Utf8.GetBytes(
        (VaultFiles.IsSpanish(vault) ? VaultRulesText.TemplateEs : VaultRulesText.TemplateEn)
        .ReplaceLineEndings("\n").Replace("{{titulo}}", VaultFiles.Title(vault), StringComparison.Ordinal) + "\n");

    public static IReadOnlyList<VaultRulesDiagnostic> ValidateSpecific(ReadOnlySpan<byte> content)
    {
        if (!TryRead(content, out var text, out var diagnostic))
        {
            return [diagnostic];
        }

        return text.EnumerateRunes().Count() > 16000
            ? [new("agents-md-too-long", "Se recomiendan como máximo 16 000 caracteres en schema/AGENTS.md.")]
            : [];
    }

    public static string Compose(DiscoveredVault vault, string systemVersion, string rulesCommit,
        IEnumerable<string> availableVaults, byte[]? specific) =>
        Compose(vault, systemVersion, rulesCommit, availableVaults, specific, false);

    internal static string Compose(DiscoveredVault vault, string systemVersion, string rulesCommit,
        IEnumerable<string> availableVaults, byte[]? specific, bool nonRegular)
    {
        ArgumentNullException.ThrowIfNull(vault);
        ArgumentException.ThrowIfNullOrWhiteSpace(systemVersion);
        ArgumentException.ThrowIfNullOrWhiteSpace(rulesCommit);
        ArgumentNullException.ThrowIfNull(availableVaults);

        var spanish = VaultFiles.IsSpanish(vault);
        var common = spanish ? VaultRulesText.CommonEs : VaultRulesText.CommonEn;
        var text = new StringBuilder(common.ReplaceLineEndings("\n"))
            .Append(spanish ? "\n\n## Contexto del vault\n\n" : "\n\n## Vault context\n\n")
            .Append(spanish ? "- Versión del sistema: " : "- System version: ").AppendLine(VaultFiles.SingleLine(systemVersion))
            .Append(spanish ? "- Commit de las reglas propias: " : "- Vault-specific rules commit: ").AppendLine(VaultFiles.SingleLine(rulesCommit))
            .Append("- Vault: ").Append(vault.Name);
        if (vault.Config.Title is not null)
        {
            text.Append(" — ").Append(VaultFiles.Title(vault));
        }

        text.Append(spanish ? "\n- Idioma por defecto: " : "\n- Default language: ")
            .AppendLine(VaultFiles.SingleLine(vault.Config.Language))
            .Append(spanish ? "- Otros vaults: " : "- Other vaults: ");
        var others = availableVaults.Where(name => name != vault.Name).Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal).ToArray();
        text.AppendLine(others.Length > 0 ? string.Join(", ", others) : spanish ? "(ninguno)" : "(none)");
        text.Append(spanish ? "\n### Política efectiva\n\n" : "\n### Effective policy\n\n");
        foreach (var operation in Operations)
        {
            var fallback = operation is "delete_page" or "retire_source" ? VaultWritePolicy.Propose : VaultWritePolicy.Direct;
            AddPolicy("operations", operation, vault.Config.Policy?.Operations.GetValueOrDefault(operation, fallback) ?? fallback);
        }

        foreach (var type in Enum.GetNames<PageType>().Select(type => type.ToLowerInvariant()))
        {
            AddPolicy("page_types", type, vault.Config.Policy?.PageTypes.GetValueOrDefault(type) ?? VaultWritePolicy.Direct);
        }

        text.Append(spanish
            ? "\nUn cambio propuesto no entra en el vault hasta que el propietario lo aprueba."
            : "\nA proposed change does not enter the vault until the owner approves it.");
        text.Append(spanish
            ? "\n\n## Reglas propias\n\nSi las reglas propias contradicen las comunes, prevalecen las comunes.\n\n"
            : "\n\n## Vault-specific rules\n\nIf the vault-specific rules contradict the common rules, the common rules prevail.\n\n");
        if (nonRegular)
        {
            text.Append(spanish ? "`schema/AGENTS.md` no es un fichero regular.\n" : "`schema/AGENTS.md` is not a regular file.\n");
        }
        else if (specific is null)
        {
            text.Append(spanish ? "Falta `schema/AGENTS.md`.\n" : "`schema/AGENTS.md` is missing.\n");
        }
        else if (TryRead(specific, out var own, out var diagnostic))
        {
            return text.ToString().ReplaceLineEndings("\n") + own;
        }
        else
        {
            text.Append(spanish ? "Reglas propias omitidas: " + diagnostic.Message
                : diagnostic.Code == "schema-agents-frontmatter"
                    ? "Vault-specific rules omitted: `schema/AGENTS.md` has frontmatter."
                    : "Vault-specific rules omitted: `schema/AGENTS.md` must be UTF-8 without BOM and use LF.").Append('\n');
        }

        return text.ToString().ReplaceLineEndings("\n");

        void AddPolicy(string group, string key, VaultWritePolicy mode) =>
            text.Append("- `").Append(group).Append('.').Append(key).Append("`: ")
                .AppendLine(mode == VaultWritePolicy.Propose ? "propose" : "direct");
    }

    private static bool TryRead(ReadOnlySpan<byte> content, out string text, out VaultRulesDiagnostic diagnostic)
    {
        diagnostic = new("schema-agents-encoding", "schema/AGENTS.md debe usar UTF-8 sin BOM y saltos LF.");
        try
        {
            text = PageDocument.Utf8.GetString(content);
        }
        catch (DecoderFallbackException)
        {
            text = string.Empty;
            return false;
        }

        if (text.StartsWith('\uFEFF') || text.Contains('\r') || text.Contains('\0'))
        {
            return false;
        }

        using var lines = new StringReader(text);
        if (lines.ReadLine()?.TrimEnd() == "---")
        {
            while (lines.ReadLine() is { } line)
            {
                if (line.TrimEnd() is "---" or "...")
                {
                    diagnostic = new("schema-agents-frontmatter", "schema/AGENTS.md no admite frontmatter.");
                    return false;
                }
            }
        }

        return true;
    }
}
