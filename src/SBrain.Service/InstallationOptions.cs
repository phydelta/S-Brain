using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using SBrain.Vault;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace SBrain.Service;

internal sealed record RepositoryOptions(string Id, string Remote, string Branch, string? Credential = null);

internal sealed record InstallationOptions(string DataDirectory, IReadOnlyList<RepositoryOptions> Repositories,
    int SyncIntervalSeconds = 60, int SyncRetryMaxSeconds = 900, int LintFullIntervalHours = 24,
    string OwnerName = "Propietario", string OwnerEmail = "owner@s-brain.invalid", int ResponseChars = 40_000,
    int RawFileMib = 100, int SourceInlineMib = 5, bool AllowHttp = false, int HttpsPort = 8443,
    int HttpPort = 8080, string BackupDirectory = "/backups", string BackupTime = "03:00", int BackupKeep = 14,
    int StorageReserveGib = 2, int StorageReservePercent = 5, string SecretsDirectory = "/run/secrets",
    string? RepositoriesFile = null, IReadOnlyList<IPNetwork>? AllowedNetworks = null,
    IReadOnlyList<IPNetwork>? TrustedProxies = null)
{
    private static readonly Regex Identifier = new(@"\A[a-z0-9]+(-[a-z0-9]+)*\z", RegexOptions.CultureInvariant);
    private static readonly Regex ScpRemote = new(@"\A[A-Za-z0-9._-]+@[A-Za-z0-9._-]+:[^\s]+\z", RegexOptions.CultureInvariant);

    /// <summary>Claves de los servidores SSH (SEC-006), junto a <c>repos.yaml</c>.</summary>
    internal string KnownHostsFile =>
        Path.Combine(Path.GetDirectoryName(RepositoriesFile) is { Length: > 0 } config ? config : "/config", "known_hosts");

    internal NetworkAccess Network => new(AllowedNetworks ?? NetworkAccess.DefaultAllowed, TrustedProxies ?? []);

    internal static bool IsScpRemote(string remote) => ScpRemote.IsMatch(remote);

    internal long RawFileBytes => RawFileMib * 1024L * 1024L;
    internal long SourceInlineBytes => SourceInlineMib * 1024L * 1024L;

    /// <summary>Reserva de disco (NFR-026): el mayor de los GiB fijos y el porcentaje del volumen.</summary>
    internal long StorageReserveBytes(long volumeBytes) =>
        Math.Max(StorageReserveGib * 1024L * 1024L * 1024L, (long)(volumeBytes / 100m * StorageReservePercent));

    internal VaultSyncOptions Synchronization(RepositoryOptions repo) =>
        new(repo.Id, repo.Branch, SyncIntervalSeconds, SyncRetryMaxSeconds, OwnerName, OwnerEmail,
            Access: GitCredentials.Access(repo, this));

    internal static InstallationOptions Load(string repositoriesFile, string settingsFile, string dataDirectory,
        string secretsDirectory = "/run/secrets")
    {
        var errors = new List<string>();
        var repositories = ReadRepositories(repositoriesFile, errors);
        var settings = File.Exists(settingsFile) ? Read(settingsFile) : new YamlMappingNode();
        CheckKeys(settings, "settings.yaml", errors, "server", "network", "session", "limits", "lint",
            "storage", "backup", "log", "telemetry", "sync", "git", "time_zone");
        var server = Section(settings, "server", errors, "https_port", "allow_http", "http_port");
        var network = Section(settings, "network", errors, "allowed", "trusted_proxies");
        var allowed = Networks(network, "allowed", errors);
        if (allowed is { Count: 0 })
        {
            errors.Add("network.allowed: se requiere al menos una red.");
        }
        var proxies = Networks(network, "trusted_proxies", errors);
        var backup = Section(settings, "backup", errors, "time", "keep");
        var storage = Section(settings, "storage", errors, "reserve_gib", "reserve_percent");
        var sync = Section(settings, "sync", errors, "interval_seconds", "retry_max_seconds");
        var lint = Section(settings, "lint", errors, "full_interval_hours");
        var git = Section(settings, "git", errors, "owner_name", "owner_email");
        var limits = Section(settings, "limits", errors, "mcp_response_chars", "raw_file_mib",
            "source_inline_mib");
        var interval = Integer(sync, "interval_seconds", "sync", 60, 15, 3600, errors);
        var retry = Integer(sync, "retry_max_seconds", "sync", 900, 1, (int)(uint.MaxValue / 1000), errors);
        var full = Integer(lint, "full_interval_hours", "lint", 24, 1, 8760, errors);
        var owner = Text(git, "owner_name", "git", errors, optional: true) ?? "Propietario";
        var email = Text(git, "owner_email", "git", errors, optional: true) ?? "owner@s-brain.invalid";
        var responseChars = Integer(limits, "mcp_response_chars", "limits", 40_000, 1, int.MaxValue, errors);
        var rawFile = Integer(limits, "raw_file_mib", "limits", 100, 1, 1_000_000, errors);
        var inline = Integer(limits, "source_inline_mib", "limits", 5, 1, 1_000_000, errors);
        var httpsPort = Integer(server, "https_port", "server", 8443, 1, 65535, errors);
        var httpPort = Integer(server, "http_port", "server", 8080, 1, 65535, errors);
        var allowHttp = Boolean(server, "allow_http", "server", false, errors);
        var backupKeep = Integer(backup, "keep", "backup", 14, 1, 3650, errors);
        var reserveGib = Integer(storage, "reserve_gib", "storage", 2, 0, 1_000_000, errors);
        var reservePercent = Integer(storage, "reserve_percent", "storage", 5, 0, 99, errors);
        var backupTime = Text(backup, "time", "backup", errors, optional: true) ?? "03:00";
        if (!Regex.IsMatch(backupTime, @"\A(?:[01][0-9]|2[0-3]):[0-5][0-9]\z"))
        {
            errors.Add("backup.time: se requiere una hora HH:mm.");
        }
        if (errors.Count != 0)
        {
            throw new InvalidDataException(string.Join(Environment.NewLine, errors));
        }
        return new(Path.GetFullPath(dataDirectory), repositories, interval, retry, full, owner, email,
            responseChars, rawFile, inline, allowHttp, httpsPort, httpPort, "/backups", backupTime, backupKeep,
            reserveGib, reservePercent, secretsDirectory, repositoriesFile, allowed, proxies);
    }

    /// <summary>Lee y valida solo <c>repos.yaml</c> (REPO-003).</summary>
    /// <exception cref="InvalidDataException">El fichero no es válido; el mensaje lleva cada error con su campo.</exception>
    internal static IReadOnlyList<RepositoryOptions> LoadRepositories(string repositoriesFile)
    {
        var errors = new List<string>();
        var repositories = ReadRepositories(repositoriesFile, errors);
        return errors.Count == 0 ? repositories
            : throw new InvalidDataException(string.Join(Environment.NewLine, errors));
    }

    private static List<RepositoryOptions> ReadRepositories(string repositoriesFile, List<string> errors)
    {
        var root = Read(repositoriesFile);
        CheckKeys(root, "repos.yaml", errors, "version", "repos");
        if (Get(root, "version") is not YamlScalarNode { Style: ScalarStyle.Plain, Value: "1" })
        {
            errors.Add("version: se requiere el entero 1.");
        }

        var repositories = new List<RepositoryOptions>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var targets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (Get(root, "repos") is not YamlSequenceNode { Children.Count: > 0 } entries)
        {
            errors.Add("repos: se requiere al menos un repositorio.");
        }
        else
        {
            for (var i = 0; i < entries.Children.Count; i++)
            {
                var field = $"repos[{i}]";
                if (entries.Children[i] is not YamlMappingNode entry)
                {
                    errors.Add($"{field}: se requiere un objeto.");
                    continue;
                }

                CheckKeys(entry, field, errors, "id", "remote", "provider", "branch", "credential");
                var id = Text(entry, "id", field, errors);
                var remote = Text(entry, "remote", field, errors);
                var provider = Text(entry, "provider", field, errors);
                var branch = Text(entry, "branch", field, errors, optional: true) ?? "main";
                var credential = Text(entry, "credential", field, errors, optional: true);
                if (id is not null && (id.Length > 64 || !Identifier.IsMatch(id) || !ids.Add(id)))
                {
                    errors.Add($"{field}.id: se requiere un identificador único de hasta 64 caracteres.");
                }
                if (provider is not null and not ("github" or "gitea"))
                {
                    errors.Add($"{field}.provider: se requiere github o gitea.");
                }
                if (remote?.StartsWith("http://", StringComparison.OrdinalIgnoreCase) == true)
                {
                    errors.Add($"{field}.remote: no se admite http://, que envía la credencial sin cifrar; use https:// o SSH.");
                }
                else if (remote is not null && !ValidRemote(remote))
                {
                    errors.Add($"{field}.remote: se requiere una URL Git sin credenciales ni parámetros.");
                }
                else if (remote is not null && !targets.Add(RemoteIdentity(remote)))
                {
                    errors.Add($"{field}.remote: el repositorio ya figura en la instalación.");
                }
                if (id is not null && remote is not null)
                {
                    repositories.Add(new(id, remote, branch, credential));
                }
            }
        }

        return repositories;
    }

    private static bool ValidRemote(string remote)
    {
        if (remote.Any(char.IsWhiteSpace) || remote.Contains('\\'))
        {
            return false;
        }
        if (ScpRemote.IsMatch(remote))
        {
            return !remote.Contains('?') && !remote.Contains('#');
        }
        return Uri.TryCreate(remote, UriKind.Absolute, out var uri) && uri.Host.Length != 0 &&
            uri.AbsolutePath.Length > 1 && uri.Query.Length == 0 && uri.Fragment.Length == 0 &&
            (uri.Scheme == "ssh" && !uri.UserInfo.Contains(':') && !uri.UserInfo.Contains('%') ||
                uri.Scheme == "https" && uri.UserInfo.Length == 0);
    }

    /// <summary>Si dos direcciones son del mismo repositorio remoto, aunque cambie el protocolo.</summary>
    internal static bool SameRemote(string left, string right) =>
        string.Equals(RemoteIdentity(left), RemoteIdentity(right), StringComparison.OrdinalIgnoreCase);

    private static string RemoteIdentity(string remote)
    {
        var identity = ScpRemote.IsMatch(remote)
            ? remote[(remote.IndexOf('@') + 1)..].Replace(':', '/')
            : Uri.TryCreate(remote, UriKind.Absolute, out var uri)
                ? uri.Host + (uri.IsDefaultPort ? "" : $":{uri.Port}") + Uri.UnescapeDataString(uri.AbsolutePath)
                : remote;
        identity = identity.TrimEnd('/');
        return identity.EndsWith(".git", StringComparison.OrdinalIgnoreCase) ? identity[..^4] : identity;
    }

    private static YamlMappingNode Read(string path)
    {
        try
        {
            using var reader = File.OpenText(path);
            var stream = GuardedYaml.Load(reader);
            if (stream.Documents is [{ RootNode: YamlMappingNode root }])
            {
                return root;
            }
        }
        catch (YamlException error)
        {
            throw new InvalidDataException($"{Path.GetFileName(path)}: YAML no válido en la línea {error.Start.Line}.", error);
        }
        // El analizador léxico de YamlDotNet lanza InvalidOperationException (p. ej. lista sin cerrar), sin posición.
        catch (InvalidOperationException error)
        {
            throw new InvalidDataException($"{Path.GetFileName(path)}: YAML no válido.", error);
        }
        throw new InvalidDataException($"{Path.GetFileName(path)}: se requiere un único documento YAML de tipo objeto.");
    }

    private static YamlNode? Get(YamlMappingNode node, string key) =>
        node.Children.TryGetValue(new YamlScalarNode(key), out var value) ? value : null;

    private static void CheckKeys(YamlMappingNode map, string field, List<string> errors, params string[] keys)
    {
        foreach (var key in map.Children.Keys)
        {
            if (key is not YamlScalarNode { Value: { } name } || !keys.Contains(name, StringComparer.Ordinal))
            {
                errors.Add($"{field}: campo no admitido ({key}).");
            }
        }
    }

    private static YamlMappingNode Section(YamlMappingNode map, string key, List<string> errors, params string[] keys)
    {
        if (Get(map, key) is { } value)
        {
            if (value is YamlMappingNode section)
            {
                CheckKeys(section, key, errors, keys);
                return section;
            }
            errors.Add($"{key}: se requiere un objeto.");
        }
        return new();
    }

    private static string? Text(YamlMappingNode map, string key, string field, List<string> errors, bool optional = false)
    {
        var value = Get(map, key);
        if (value is null && optional)
        {
            return null;
        }
        if (value is YamlScalarNode { Value: { } text } && !string.IsNullOrWhiteSpace(text) &&
            !text.Any(char.IsControl))
        {
            return text;
        }
        errors.Add($"{field}.{key}: se requiere texto no vacío y sin caracteres de control.");
        return null;
    }

    /// <returns>Las redes de la lista, o <c>null</c> si la clave no está o no es válida.</returns>
    private static List<IPNetwork>? Networks(YamlMappingNode map, string key, List<string> errors)
    {
        if (Get(map, key) is not { } value)
        {
            return null;
        }
        if (value is not YamlSequenceNode items)
        {
            errors.Add($"network.{key}: se requiere una lista de redes.");
            return null;
        }
        var networks = new List<IPNetwork>();
        var valid = true;
        for (var i = 0; i < items.Children.Count; i++)
        {
            if (items.Children[i] is YamlScalarNode { Value: { } text } && NetworkAccess.TryParse(text, out var network))
            {
                networks.Add(network);
            }
            else
            {
                valid = false;
                errors.Add($"network.{key}[{i}]: se requiere una dirección IP o una red CIDR, como 192.168.1.0/24.");
            }
        }
        return valid ? networks : null;
    }

    private static int Integer(YamlMappingNode map, string key, string field, int fallback, int min, int max,
        List<string> errors)
    {
        if (Get(map, key) is { } value)
        {
            if (value is YamlScalarNode { Style: ScalarStyle.Plain, Value: { } text } &&
                int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number) &&
                number >= min && number <= max)
            {
                return number;
            }
            errors.Add($"{field}.{key}: se requiere un entero entre {min} y {max}.");
        }
        return fallback;
    }

    private static bool Boolean(YamlMappingNode map, string key, string field, bool fallback,
        List<string> errors)
    {
        if (Get(map, key) is { } value)
        {
            if (value is YamlScalarNode { Style: ScalarStyle.Plain, Value: "true" })
            {
                return true;
            }
            if (value is YamlScalarNode { Style: ScalarStyle.Plain, Value: "false" })
            {
                return false;
            }
            errors.Add($"{field}.{key}: se requiere true o false.");
        }
        return fallback;
    }
}
