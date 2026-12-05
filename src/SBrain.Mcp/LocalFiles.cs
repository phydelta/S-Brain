namespace SBrain.Mcp;

/// <summary>Reglas de las rutas locales de <c>file_path</c> y <c>save_to</c> (MCP-034, MCP-035, SEC-034, SEC-035).</summary>
internal sealed class LocalFiles(AdapterOptions options)
{
    private static readonly StringComparison Comparison = OperatingSystem.IsLinux()
        ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

    /// <summary>Ruta absoluta sin <c>..</c> y con los enlaces simbólicos de cada componente resueltos.</summary>
    internal static string Resolve(string path)
    {
        var full = Path.GetFullPath(path);
        var root = Path.GetPathRoot(full)!;
        var current = root;
        var parts = full[root.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < parts.Length; i++)
        {
            current = Path.Combine(current, parts[i]);
            FileSystemInfo info = Directory.Exists(current) ? new DirectoryInfo(current) : new FileInfo(current);
            if (info.Exists && info.LinkTarget is not null)
            {
                var target = info.ResolveLinkTarget(returnFinalTarget: true);
                if (target is not null)
                {
                    return Resolve(Path.Combine([target.FullName, .. parts[(i + 1)..]]));
                }
            }
        }
        return current;
    }

    /// <summary>Comprueba una ruta para leer o escribir y devuelve la ruta resuelta, o el motivo del rechazo.</summary>
    internal (string? Path, string? Error) Check(string? path, bool write)
    {
        if (string.IsNullOrEmpty(path) || !Path.IsPathFullyQualified(path))
        {
            return (null, "La ruta debe ser absoluta.");
        }
        string resolved;
        try
        {
            resolved = Resolve(path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return (null, "No se pudo resolver la ruta.");
        }
        var root = Path.GetPathRoot(resolved)!;
        if (resolved[root.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries)
            .Any(part => part.StartsWith('.')))
        {
            return (null, "La ruta contiene una carpeta o un fichero oculto.");
        }
        string token;
        try
        {
            token = Resolve(options.TokenFile);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            token = options.TokenFile;
        }
        if (string.Equals(resolved, token, Comparison))
        {
            return (null, "La ruta es la del fichero del token.");
        }
        var allowed = write ? options.AllowedWriteDirs : options.AllowedReadDirs;
        if (allowed.Count > 0 && !allowed.Any(directory => resolved.StartsWith(
                Path.TrimEndingDirectorySeparator(directory) + Path.DirectorySeparatorChar, Comparison)))
        {
            return (null, "La ruta no está dentro de las carpetas permitidas.");
        }
        if (write)
        {
            return File.Exists(resolved) || Directory.Exists(resolved)
                ? (null, "La ruta de destino ya existe.")
                : (resolved, null);
        }
        var info = new FileInfo(resolved);
        return info.Exists && (info.Attributes & (FileAttributes.Directory | FileAttributes.Device)) == 0
            ? (resolved, null)
            : (null, "La ruta no es un fichero normal existente.");
    }
}
