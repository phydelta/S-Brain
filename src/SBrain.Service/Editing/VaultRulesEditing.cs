using SBrain.Vault;

namespace SBrain.Service;

/// <summary>Edición de <c>schema/AGENTS.md</c> y <c>vault.yaml</c> por el propietario (UI-049), con la misma base y el mismo
/// choque que las páginas (UI-039, UI-040).</summary>
internal sealed class VaultRulesEditing(ServiceContent content, VaultInstallation installation)
{
    /// <summary>Ficheros que se editan, en el orden en que se ofrecen.</summary>
    internal static IReadOnlyList<string> Files { get; } = [VaultFiles.Rules, VaultFiles.Marker];

    /// <returns>La versión y el texto actuales, o <c>null</c> si el vault no está disponible. Un fichero que falta se abre vacío.</returns>
    internal (string Base, string Text)? Open(string vault, string path)
    {
        if (!Files.Contains(path) || content.Read().Find(vault) is not { } target)
        {
            return null;
        }
        return (target.Commit, OwnerWrites.ReadText(target.Vault, target.Commit, path) ?? "");
    }

    internal static IReadOnlyList<EditorIssue> Validate(string path, string text) => path == VaultFiles.Marker
        ? new VaultLoader().LoadText(text).Errors.Select(error => new EditorIssue(error.Line ?? 1, 1,
            $"{error.Path}: {error.Message}", error.Code, EditorIssueSeverity.Error)).OrderBy(issue => issue.Line).ToArray()
        : VaultRules.ValidateSpecific(PageDocument.Utf8.GetBytes(text)).Select(error => new EditorIssue(1, 1, error.Message, error.Code,
            error.Code == "agents-md-too-long" ? EditorIssueSeverity.Warning : EditorIssueSeverity.Error)).ToArray();

    internal async Task<EditorSaveResult> SaveAsync(string vault, string path, string @base, string text, string? description)
    {
        var issues = Validate(path, text);
        if (issues.Any(issue => issue.Severity == EditorIssueSeverity.Error))
        {
            return new(EditorSaveOutcome.Invalid, issues);
        }
        var result = await installation.WriteAsync(vault, _ =>
            new(VaultOperationChanges.OwnerRules(vault, @base, path, text, PageEditing.Description(description)), []));
        if (result.Stale)
        {
            var current = Open(vault, path);
            return new(EditorSaveOutcome.Stale, issues, CurrentText: current?.Text, CurrentBase: current?.Base ?? result.Revision);
        }
        return result.Done
            ? new(result.Outcome == VaultSyncWriteOutcome.Unchanged ? EditorSaveOutcome.Unchanged : EditorSaveOutcome.Saved, issues, result.Revision)
            : new(EditorSaveOutcome.Failed, issues, Errors: result.Errors);
    }
}
