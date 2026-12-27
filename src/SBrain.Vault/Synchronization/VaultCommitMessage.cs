using System.Globalization;

namespace SBrain.Vault;

public sealed record VaultChangeAttribution(VaultSyncActor Actor, string? Token, bool IsExternal, bool IsReviewed);

public static class VaultCommitMessage
{
    public static string Format(VaultSyncCommit commit)
    {
        ArgumentNullException.ThrowIfNull(commit);
        var (operation, type, subject, body, specific) = commit.Operation switch
        {
            VaultSyncOperation.WritePage => ("write-page", "page", Need(commit.Page), commit.Body, Tags(("Page", commit.Page))),
            VaultSyncOperation.Ingest => ("ingest", "ingest", Need(commit.Subject), commit.Body, Tags(("Source", commit.Source))),
            VaultSyncOperation.RegisterSource => ("register-source", "source", Need(commit.Source), commit.Body, Tags(("Source", commit.Source))),
            VaultSyncOperation.Query => ("query", "query", Need(commit.Subject), Need(commit.Body, multiline: true), Tags(("Page", commit.Page))),
            VaultSyncOperation.Rename => ("rename", "rename", $"{Need(commit.From)} -> {Need(commit.Page)}", null, Tags(("Page", commit.Page), ("From", commit.From))),
            VaultSyncOperation.Delete => ("delete", "delete", Need(commit.Page), null, Tags(("Page", commit.Page))),
            VaultSyncOperation.Retire => ("retire", "retire", Need(commit.Path), null, commit.Source is null
                ? Tags(("Path", commit.Path)) : Tags(("Path", commit.Path), ("Source", commit.Source))),
            VaultSyncOperation.AddAsset => ("add-asset", "asset", Need(commit.Path), null, Tags(("Path", commit.Path))),
            VaultSyncOperation.EditRules => ("edit-rules", "rules", Need(commit.Path), Need(commit.Body, multiline: true), Tags(("Path", commit.Path))),
            VaultSyncOperation.AcceptLintException => ("accept-lint-exception", "lint",
                $"accept {Need(commit.Rule)} {Need(commit.Path)}", Need(commit.Body, multiline: true), Tags(("Rule", commit.Rule), ("Path", commit.Path))),
            VaultSyncOperation.CreateVault => ("create-vault", "vault", "create", null, ""),
            VaultSyncOperation.RegenerateIndex => ("regenerate-index", "index", "regenerate", null, ""),
            VaultSyncOperation.Review when commit.Actor == VaultSyncActor.Owner =>
                ("review", "review", Need(commit.Page), null, Tags(("Reviewed", commit.Page))),
            VaultSyncOperation.Migrate => ("migrate", "migrate", Need(commit.Subject), Need(commit.Body, multiline: true),
                Tags(("Migration", commit.Migration))),
            _ => throw new ArgumentException("La operación de commit o su actor no están admitidos.", nameof(commit))
        };

        var scope = Need(commit.Scope ?? commit.Vault);
        if (!SourcePaths.IsPortableSegment(scope) || scope.Any(character => character is '(' or ')' or ':' || char.IsWhiteSpace(character)))
        {
            throw new ArgumentException("Ámbito de commit no válido.", nameof(commit));
        }

        var headline = $"{type}({scope}): {subject}";
        var runes = headline.EnumerateRunes().ToArray();
        if (runes.Length > 72)
        {
            var prefix = $"{type}({scope}): ";
            var available = 71 - prefix.EnumerateRunes().Count();
            headline = prefix + (available > 0
                ? string.Concat(subject.EnumerateRunes().Take(available).Select(rune => rune.ToString())).TrimEnd()
                : "") + "…";
        }

        var vaults = (commit.Operation == VaultSyncOperation.Migrate ? [] : new[] { Need(commit.Vault) })
            .Concat(commit.AdditionalVaults ?? []).Distinct(StringComparer.Ordinal);
        var author = Tags(("Actor", ActorName(commit.Actor)));
        if (commit.Actor == VaultSyncActor.Agent)
        {
            author += Tags(("Token", commit.Token));
        }
        else if (commit.Token is not null)
        {
            throw new ArgumentException("Solo un agente lleva un nombre de token.", nameof(commit));
        }

        var approval = commit.Proposal is null ? "" : Tags(("Proposal", commit.Proposal), ("Approved-By", "owner"));
        return headline + "\n\n" + (string.IsNullOrWhiteSpace(body) ? "" : Need(body, multiline: true) + "\n\n") +
            Tags(("Operation", operation)) + string.Concat(vaults.Select(vault => Tags(("Vault", vault)))) +
            specific + author + approval +
            (commit.Conflict is null ? "" : Tags(("Conflict", commit.Conflict), ("Resolved-By", "owner")));
    }

    internal static GitAuthor Author(VaultSyncCommit commit, VaultSyncOptions options) => commit.Actor switch
    {
        VaultSyncActor.Owner => new(Need(options.OwnerName), Need(options.OwnerEmail)),
        VaultSyncActor.Agent => new($"{Need(commit.Token)} (agente)", "agent@s-brain.invalid"),
        VaultSyncActor.System => new("S-Brain", "system@s-brain.invalid"),
        _ => throw new ArgumentOutOfRangeException(nameof(commit))
    };

    internal static string ActorName(VaultSyncActor actor) => actor switch
    {
        VaultSyncActor.Owner => "owner",
        VaultSyncActor.Agent => "agent",
        VaultSyncActor.System => "system",
        _ => throw new ArgumentOutOfRangeException(nameof(actor))
    };

    internal static string Resolved(string message, string id) =>
        message.TrimEnd('\r', '\n') + "\n" + Tags(("Conflict", id), ("Resolved-By", "owner"));

    internal static List<KeyValuePair<string, string>> Trailers(SourceGit git, string message)
    {
        using var output = new MemoryStream();
        // Sin --no-divider, una línea «---» del texto de un agente acabaría el mensaje y ocultaría los trailers.
        git.Run(["interpret-trailers", "--parse", "--no-divider"], PageDocument.Utf8.GetBytes(message), stream => stream.CopyTo(output));
        return PageDocument.Utf8.GetString(output.ToArray()).Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Split(':', 2)).Where(parts => parts.Length == 2)
            .Select(parts => KeyValuePair.Create(parts[0].Trim(), parts[1].Trim())).ToList();
    }

    internal static VaultChangeAttribution Attribution(IReadOnlyList<KeyValuePair<string, string>> trailers,
        string? page = null, bool changed = true)
    {
        var actorValue = Trailer(trailers, "Actor");
        var actor = actorValue switch
        {
            "agent" => VaultSyncActor.Agent,
            "system" => VaultSyncActor.System,
            _ => VaultSyncActor.Owner
        };
        var reviewed = (page is not null && trailers.Any(item =>
                item.Key.Equals("S-Brain-Reviewed", StringComparison.OrdinalIgnoreCase) && item.Value == page)) ||
            (changed && (actor != VaultSyncActor.Agent || Trailer(trailers, "Approved-By") is not null ||
                Trailer(trailers, "Resolved-By") is not null));
        return new(actor, actor == VaultSyncActor.Agent ? Trailer(trailers, "Token") : null,
            actorValue is null, reviewed);
    }

    internal static string? Trailer(IReadOnlyList<KeyValuePair<string, string>> trailers, string name) =>
        trailers.LastOrDefault(item => item.Key.Equals($"S-Brain-{name}", StringComparison.OrdinalIgnoreCase)).Value;

    /// <summary>Vault principal de la operación: su primer <c>S-Brain-Vault</c>. Los demás son de páginas reescritas.</summary>
    internal static string? Vault(IReadOnlyList<KeyValuePair<string, string>> trailers) =>
        trailers.FirstOrDefault(item => item.Key.Equals("S-Brain-Vault", StringComparison.OrdinalIgnoreCase)).Value;

    private static string Tags(params (string Key, string? Value)[] tags) =>
        string.Concat(tags.Select(tag => string.Create(CultureInfo.InvariantCulture, $"S-Brain-{tag.Key}: {Need(tag.Value)}\n")));

    private static string Need(string? value, bool multiline = false)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Any(character => char.IsControl(character) &&
                character != '\t' && !(multiline && character is '\n' or '\r')))
        {
            throw new ArgumentException("Falta un valor del commit o contiene caracteres no admitidos.");
        }

        return multiline ? value.ReplaceLineEndings("\n").Trim() : value.Trim();
    }
}
