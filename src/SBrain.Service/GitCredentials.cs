namespace SBrain.Service;

/// <summary>Diagnóstico de las credenciales git (SEC-030): dice cuál falla y por qué, nunca su contenido.</summary>
internal static class GitCredentials
{
    // Respuestas de git, ssh, curl y git-lfs cuando el remoto no acepta la credencial o git no tiene ninguna. Un
    // «Repository not found» no está: GitHub lo devuelve también si el repositorio no existe.
    private static readonly string[] Rejections =
    [
        "Authentication failed", "Authentication required", "Authorization error", "Invalid username or password",
        "Invalid username or token", "could not read Username", "could not read Password", "Permission denied (",
        "returned error: 401", "returned error: 403",
        // Clave SSH aceptada pero sin permiso de escritura: solo falla la publicación.
        "marked as read only", "ERROR: Permission to "
    ];

    /// <summary>Problema de los ficheros de la credencial (DEP-023), o <c>null</c> si no hay ninguno o el repositorio
    /// no declara credencial.</summary>
    internal static string? Problem(string? name, string secretsDirectory)
    {
        if (name is null)
        {
            return null;
        }
        var key = Check(Path.Combine(secretsDirectory, $"git-{name}.key"));
        var token = Check(Path.Combine(secretsDirectory, $"git-{name}.token"));
        return (key, token) switch
        {
            (FileState.Missing, FileState.Missing) => $"Credencial «{name}»: falta su fichero.",
            (not FileState.Missing, not FileState.Missing) =>
                $"Credencial «{name}»: mal configurada, existen a la vez el fichero .key y el .token.",
            _ when key == FileState.Unreadable || token == FileState.Unreadable =>
                $"Credencial «{name}»: no se puede leer su fichero.",
            _ => null
        };
    }

    internal static bool IsRejection(string? gitError) => gitError is not null &&
        Rejections.Any(text => gitError.Contains(text, StringComparison.OrdinalIgnoreCase));

    internal static string Rejected(string? name) => name is null
        ? "El remoto rechaza el acceso y el repositorio no declara ninguna credencial."
        : $"Credencial «{name}»: el remoto la rechaza.";

    private static FileState Check(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            return FileState.Readable;
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            return FileState.Missing;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return FileState.Unreadable;
        }
    }

    private enum FileState { Missing, Unreadable, Readable }
}
