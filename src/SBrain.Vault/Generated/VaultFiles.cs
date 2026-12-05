namespace SBrain.Vault;

internal static class VaultFiles
{
    internal const string Marker = "vault.yaml";
    internal const string Index = "index.md";
    internal const string Log = "log.md";
    internal const string Rules = "schema/AGENTS.md";
    internal const string Ignore = ".gitignore";

    internal static string SafePath(string root, string relativePath)
    {
        var current = root;
        RejectLink(current);
        foreach (var segment in relativePath.Split('/'))
        {
            current = Path.Combine(current, segment);
            RejectLink(current);
        }

        return current;
    }

    internal static byte[]? Read(string root, string path)
    {
        try
        {
            return File.ReadAllBytes(SafePath(root, path));
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    internal static bool IsLink(FileSystemInfo entry) => entry.Attributes.HasFlag(FileAttributes.ReparsePoint);

    internal static string Title(DiscoveredVault vault) => SingleLine(vault.Config.Title ?? vault.Name);

    internal static string SingleLine(string value) => value.ReplaceLineEndings(" ");

    internal static bool IsSpanish(DiscoveredVault vault) => vault.Config.Language == "es";

    internal static bool HasIgnoreRule(byte[]? current)
    {
        if (current is null)
        {
            return false;
        }

        using var lines = new StringReader(System.Text.Encoding.UTF8.GetString(current).TrimStart('\uFEFF'));
        var ignored = false;
        while (lines.ReadLine() is { } line)
        {
            // Una negación posterior exacta deshace el patrón anterior.
            switch (line.TrimEnd(' '))
            {
                case ".kb/": ignored = true; break;
                case "!.kb/": ignored = false; break;
            }
        }

        return ignored;
    }

    private static void RejectLink(string path)
    {
        try
        {
            if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
            {
                throw new IOException($"No se admite un enlace en la ruta administrada '{path}'.");
            }
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            // Es válido que aún no exista un fichero que se va a crear.
        }
    }
}
