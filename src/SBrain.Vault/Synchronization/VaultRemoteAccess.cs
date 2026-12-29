using System.Collections.Concurrent;

namespace SBrain.Vault;

/// <summary>
/// Acceso de un clon a su remoto. Git recibe <paramref name="Configuration"/> por el entorno de cada proceso, así que vale
/// también para Git LFS y los hooks y no queda escrita en el clon. Lleva rutas de ficheros, nunca secretos (SEC-028).
/// </summary>
/// <param name="Configuration">Claves y valores de configuración de Git, en orden.</param>
/// <param name="Problem">Se consulta antes de cada conexión: motivo para no conectar, o <c>null</c>.</param>
/// <param name="Redact">Quita los secretos de la salida de Git antes de que llegue a un error.</param>
public sealed record VaultRemoteAccess(IReadOnlyList<KeyValuePair<string, string>> Configuration,
    Func<string?> Problem, Func<string, string> Redact)
{
    // Prevalece sobre cualquier otra dirección, también la de .lfsconfig: Git LFS no llega a ningún servidor.
    private static readonly KeyValuePair<string, string>[] Offline =
    [
        new("credential.helper", ""), new("lfs.url", "http://127.0.0.1:1"), new("lfs.transfer.maxretries", "1")
    ];

    // Las lecturas de un clon también descargan objetos LFS y solo conocen su ruta.
    private static readonly ConcurrentDictionary<string, VaultRemoteAccess> Clones =
        new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

    internal static void Register(string repositoryPath, VaultRemoteAccess? access)
    {
        if (access is null)
        {
            Clones.TryRemove(Key(repositoryPath), out _);
        }
        else
        {
            Clones[Key(repositoryPath)] = access;
        }
    }

    internal static VaultRemoteAccess? For(string repositoryPath) => Clones.GetValueOrDefault(Key(repositoryPath));

    /// <param name="environment">Entorno del proceso Git.</param>
    /// <param name="connect">Con <c>false</c>, Git LFS solo puede usar los objetos que ya están en el clon.</param>
    internal void Apply(IDictionary<string, string?> environment, bool connect = true)
    {
        // Tendrían prioridad sobre core.sshCommand.
        environment.Remove("GIT_SSH_COMMAND");
        environment.Remove("GIT_SSH");
        // Anularían la verificación del certificado o la autoridad configurada (SEC-005).
        environment.Remove("GIT_SSL_NO_VERIFY");
        environment.Remove("GIT_SSL_CAINFO");
        var count = environment.TryGetValue("GIT_CONFIG_COUNT", out var value) && int.TryParse(value, out var existing)
            ? existing : 0;
        foreach (var (key, setting) in connect ? Configuration : Offline)
        {
            environment[$"GIT_CONFIG_KEY_{count}"] = key;
            environment[$"GIT_CONFIG_VALUE_{count}"] = setting;
            count++;
        }
        environment["GIT_CONFIG_COUNT"] = count.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    private static string Key(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
}
