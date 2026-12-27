using SBrain.Vault;

namespace SBrain.Service;

/// <summary>Imágenes nuevas desde el editor (UI-047): cada una se confirma en su propio commit, antes que la página que la usa.</summary>
internal sealed class ImageIntake(ServiceContent content, VaultInstallation installation, InstallationOptions options)
{
    internal const string Accept = ".png,.jpg,.jpeg,.gif,.webp,.svg";

    internal long MaxBytes => options.RawFileBytes;

    /// <summary>Ruta relativa a <c>raw/assets/</c> para un fichero: nombre normalizado y, si está ocupado, con un número.</summary>
    /// <returns><c>null</c> si la extensión no es la de una imagen admitida (LNK-004).</returns>
    internal string? Target(string vault, string fileName)
    {
        var name = PageNames.DeriveSlug(Path.GetFileNameWithoutExtension(fileName));
        var extension = Path.GetExtension(fileName).ToLowerInvariant();
        name = name.Length == 0 ? "imagen" : name;
        if (!ReferenceMarkdown.IsImageTarget(name + extension))
        {
            return null;
        }
        var snapshot = content.Read();
        var target = snapshot.Find(vault);
        var used = target is null ? [] : snapshot.Images(target).ToHashSet(StringComparer.Ordinal);
        // El nombre de una imagen retirada no se reutiliza (VAULT-024).
        bool Taken(string path) => used.Contains(path) || target is not null && new SourceGit(target.Vault.RepositoryPath)
            .Text("log", "-1", "--format=%H", target.Commit, "--", $"{vault}/raw/assets/{path}").Length > 0;
        var candidate = name + extension;
        for (var number = 2; Taken(candidate); number++)
        {
            candidate = $"{name[..Math.Min(name.Length, 75)].TrimEnd('-')}-{number}{extension}";
        }
        return candidate;
    }

    internal Task<OwnerWriteResult> AddAsync(string vault, string target, byte[] bytes) =>
        installation.WriteAsync(vault, revision => VaultOperationChanges.Asset(vault, revision, "raw/assets/" + target, bytes));

    /// <summary>Si aún no se había puesto el cursor en el editor, el embed queda delante del frontmatter y lo rompe: pasa al
    /// final del cuerpo.</summary>
    internal static string OutOfFrontmatter(string text)
    {
        var end = text.StartsWith("![[", StringComparison.Ordinal) ? text.IndexOf("]]", StringComparison.Ordinal) + 2 : 0;
        return end > 2 && text.AsSpan(end).StartsWith("---\n") && !text.AsSpan(0, end).Contains('\n')
            ? $"{text[end..].TrimEnd('\n')}\n\n{text[..end]}\n" : text;
    }

    /// <summary>Embed de la imagen, con su texto alternativo si se puede escribir en la gramática.</summary>
    internal static string Embed(string target, string? alternative)
    {
        var text = new string((alternative ?? "").Where(character => character is not ('|' or '[' or ']' or '\r' or '\n')).ToArray()).Trim();
        return text.Length == 0 ? $"![[{target}]]" : $"![[{target}|{text}]]";
    }
}
