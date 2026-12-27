using System.Text;
using SBrain.Vault;

namespace SBrain.Service;

/// <summary>Credenciales git (SEC-023 a SEC-030): cómo las usa git y qué falla, nunca su contenido.</summary>
internal static class GitCredentials
{
    private const string Default = "default";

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

    /// <summary>Acceso al remoto con el fichero de su credencial, que git lee en cada conexión; <c>null</c> si el remoto no
    /// es de red.</summary>
    internal static VaultRemoteAccess? Access(RepositoryOptions repository, InstallationOptions installation)
    {
        if (Protocol(repository.Remote) is not { } protocol)
        {
            return null;
        }
        var secrets = installation.SecretsDirectory;
        var file = Path.Combine(secrets, FileName(repository.Credential ?? Default, protocol));
        // Primero se descarta cualquier helper heredado de la máquina.
        var configuration = new List<KeyValuePair<string, string>> { new("credential.helper", "") };
        if (protocol == RemoteProtocol.Ssh)
        {
            configuration.Add(new("core.sshCommand", SshCommand(file, installation.KnownHostsFile)));
        }
        else
        {
            // Limitado al servidor del remoto: ni una redirección ni un .lfsconfig del contenido llevan el token a otro.
            var origin = new Uri(repository.Remote).GetLeftPart(UriPartial.Authority);
            configuration.Add(new($"credential.{origin}.helper", TokenHelper(file)));
        }
        return new(configuration, () => Problem(repository, secrets), text => Redact(text, file, protocol));
    }

    /// <summary>Motivo por el que no se puede usar la credencial del repositorio (SEC-023, SEC-024, DEP-023), o <c>null</c>.
    /// Un repositorio sin <c>credential</c> usa la llamada <c>default</c>.</summary>
    internal static string? Problem(RepositoryOptions repository, string secretsDirectory)
    {
        if (Protocol(repository.Remote) is not { } protocol)
        {
            return null;
        }
        var name = repository.Credential ?? Default;
        if (name.AsSpan().ContainsAny('/', '\\') || name.Any(char.IsControl))
        {
            return $"Credencial «{name}»: el nombre no es válido.";
        }
        var key = Read(Path.Combine(secretsDirectory, FileName(name, RemoteProtocol.Ssh)));
        var token = Read(Path.Combine(secretsDirectory, FileName(name, RemoteProtocol.Http)));
        return (key.State, token.State) switch
        {
            (FileState.Missing, FileState.Missing) => repository.Credential is null
                ? $"El repositorio no declara credencial y falta el fichero de la credencial «{Default}»."
                : $"Credencial «{name}»: falta su fichero.",
            (not FileState.Missing, not FileState.Missing) =>
                $"Credencial «{name}»: mal configurada, existen a la vez el fichero .key y el .token.",
            (FileState.Unreadable, _) or (_, FileState.Unreadable) => $"Credencial «{name}»: no se puede leer su fichero.",
            (FileState.Readable, _) when protocol == RemoteProtocol.Http =>
                $"Credencial «{name}»: es una clave SSH y el remoto usa HTTPS; necesita un token.",
            (_, FileState.Readable) when protocol == RemoteProtocol.Ssh =>
                $"Credencial «{name}»: es un token y el remoto usa SSH; necesita una clave.",
            (_, FileState.Readable) when Token(token.Text) is null =>
                $"Credencial «{name}»: su fichero debe tener una línea <usuario>:<token>.",
            _ => null
        };
    }

    internal static bool IsRejection(string? gitError) => gitError is not null &&
        Rejections.Any(text => gitError.Contains(text, StringComparison.OrdinalIgnoreCase));

    /// <summary>Motivo del rechazo que devolvió git (SEC-030).</summary>
    internal static string Rejected(string? name, string? gitError = null) =>
        gitError?.Contains("UNPROTECTED PRIVATE KEY FILE", StringComparison.Ordinal) == true
            ? $"Credencial «{name ?? Default}»: SSH no la usa porque los permisos de su fichero son demasiado abiertos."
            : $"Credencial «{name ?? Default}»: el remoto la rechaza.";

    /// <summary>Motivo si no se pudo verificar la clave del servidor SSH (SEC-006), o <c>null</c>.</summary>
    internal static string? HostKeyProblem(string? gitError) =>
        gitError?.Contains("Host key verification failed", StringComparison.Ordinal) == true
            ? "La clave del servidor SSH no figura en known_hosts o no coincide."
            : null;

    private static RemoteProtocol? Protocol(string remote)
    {
        if (Uri.TryCreate(remote, UriKind.Absolute, out var uri))
        {
            switch (uri.Scheme)
            {
                case "ssh": return RemoteProtocol.Ssh;
                case "https" or "http": return RemoteProtocol.Http;
                case "file": return null;
            }
        }
        return InstallationOptions.IsScpRemote(remote) ? RemoteProtocol.Ssh : null;
    }

    private static string FileName(string name, RemoteProtocol protocol) =>
        $"git-{name}.{(protocol == RemoteProtocol.Ssh ? "key" : "token")}";

    private static string SshCommand(string key, string knownHosts) =>
        $"ssh -F none -i {Quote(ShellPath(key))} -o IdentitiesOnly=yes -o IdentityAgent=none -o BatchMode=yes " +
        // Las comillas dobles son de ssh, que admite varios ficheros separados por espacios.
        $"-o StrictHostKeyChecking=yes -o {Quote($"UserKnownHostsFile=\"{ShellPath(knownHosts)}\"")} " +
        "-o GlobalKnownHostsFile=/dev/null";

    // Solo usa órdenes internas de la shell: el token no pasa por los argumentos de ningún proceso.
    private static string TokenHelper(string file) =>
        "!f() { test \"$1\" = get || exit 0; IFS= read -r line < " + Quote(ShellPath(file)) + " || test -n \"$line\" || exit 0; " +
        "line=${line%\"$(printf '\\r')\"}; printf 'username=%s\\npassword=%s\\n' \"${line%%:*}\" \"${line#*:}\"; }; f";

    private static string ShellPath(string path)
    {
        var full = Path.GetFullPath(path);
        return OperatingSystem.IsWindows() ? full.Replace('\\', '/') : full;
    }

    private static string Quote(string text) => "'" + text.Replace("'", "'\\''", StringComparison.Ordinal) + "'";

    private static string Redact(string text, string file, RemoteProtocol protocol)
    {
        if (protocol != RemoteProtocol.Http || Token(Read(file).Text) is not { } credential)
        {
            return text;
        }
        var basic = Convert.ToBase64String(Encoding.UTF8.GetBytes(credential));
        var token = credential[(credential.IndexOf(':') + 1)..];
        return text.Replace(basic, "***", StringComparison.Ordinal)
            .Replace(token, "***", StringComparison.Ordinal)
            .Replace(Uri.EscapeDataString(token), "***", StringComparison.Ordinal);
    }

    /// <summary>La línea <c>usuario:token</c> del fichero, o <c>null</c> si no tiene ese formato.</summary>
    private static string? Token(string? text)
    {
        var line = text?.TrimEnd('\r', '\n');
        return line is not null && line.IndexOf(':') is var separator && separator > 0 && separator < line.Length - 1 &&
            !line.Any(char.IsControl) ? line : null;
    }

    private static (FileState State, string? Text) Read(string path)
    {
        try
        {
            return (FileState.Readable, File.ReadAllText(path));
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            return (FileState.Missing, null);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return (FileState.Unreadable, null);
        }
    }

    private enum RemoteProtocol { Ssh, Http }
    private enum FileState { Missing, Unreadable, Readable }
}
