using YamlDotNet.RepresentationModel;

namespace SBrain.Mcp;

/// <summary>Configuración del proceso MCP (DEP-034). Una configuración no válida impide arrancar.</summary>
internal sealed record AdapterOptions(
    Uri ServiceUrl,
    string? Token,
    string TokenFile,
    string? CaFile,
    bool AllowHttp,
    IReadOnlyList<string> AllowedReadDirs,
    IReadOnlyList<string> AllowedWriteDirs,
    string LogLevel)
{
    internal static string DefaultDirectory()
    {
        if (OperatingSystem.IsWindows())
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "S-Brain");
        }
        if (OperatingSystem.IsMacOS())
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "Library", "Application Support", "S-Brain");
        }
        var xdg = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        return Path.Combine(string.IsNullOrEmpty(xdg)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config") : xdg, "s-brain");
    }

    /// <summary>Lee <c>mcp.yaml</c>. Devuelve los errores en lugar de lanzar para que <c>check</c> los muestre.</summary>
    internal static AdapterOptions? Load(string file, Func<string, string?> environment, List<string> errors)
    {
        YamlMappingNode root;
        try
        {
            using var reader = new StreamReader(file);
            var stream = new YamlStream();
            stream.Load(reader);
            if (stream.Documents.Count != 1 || stream.Documents[0].RootNode is not YamlMappingNode mapping)
            {
                errors.Add($"{file}: debe contener un único mapa YAML.");
                return null;
            }
            root = mapping;
        }
        // YamlDotNet lanza InvalidOperationException desde su analizador léxico (p. ej. lista sin cerrar).
        catch (Exception error) when (error is IOException or UnauthorizedAccessException
            or YamlDotNet.Core.YamlException or InvalidOperationException)
        {
            errors.Add($"{file}: no se pudo leer ({error.Message}).");
            return null;
        }

        string[] known = ["service_url", "token_file", "ca_file", "allow_http", "allowed_read_dirs", "allowed_write_dirs", "log"];
        foreach (var key in root.Children.Keys.OfType<YamlScalarNode>().Select(node => node.Value)
                     .Where(key => !known.Contains(key)))
        {
            errors.Add($"{file}: clave desconocida «{key}».");
        }
        var directory = Path.GetDirectoryName(Path.GetFullPath(file))!;
        var allowHttp = Scalar(root, "allow_http") switch
        {
            null or "false" => false,
            "true" => true,
            var other => Fail<bool>($"allow_http debe ser true o false, no «{other}».")
        };
        Uri? url = null;
        if (Scalar(root, "service_url") is not { } text ||
            !Uri.TryCreate(text, UriKind.Absolute, out url) || url.Scheme is not ("https" or "http") ||
            !string.IsNullOrEmpty(url.Query) || !string.IsNullOrEmpty(url.Fragment) || url.UserInfo.Length > 0)
        {
            errors.Add($"{file}: service_url debe ser una URL https:// absoluta sin credenciales, consulta ni fragmento.");
        }
        else if (url.Scheme == "http" && !allowHttp)
        {
            errors.Add($"{file}: service_url usa http:// y allow_http no está activado (SEC-003).");
        }
        var tokenFile = Absolute(Scalar(root, "token_file") ?? Path.Combine(directory, "token"), directory);
        var caFile = Scalar(root, "ca_file") is { } ca ? Absolute(ca, directory) : null;
        if (caFile is not null && !File.Exists(caFile))
        {
            errors.Add($"{file}: ca_file no existe.");
        }
        var read = Directories(root, "allowed_read_dirs");
        var write = Directories(root, "allowed_write_dirs");
        var level = root.Children.TryGetValue(new YamlScalarNode("log"), out var log) && log is YamlMappingNode logMap
            ? Scalar(logMap, "level") ?? "info" : "info";
        if (level is not ("error" or "warning" or "info" or "debug"))
        {
            errors.Add($"{file}: log.level debe ser error, warning, info o debug.");
        }

        var token = environment("SBRAIN_TOKEN");
        if (string.IsNullOrWhiteSpace(token))
        {
            try
            {
                token = File.ReadAllText(tokenFile).Trim();
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                errors.Add($"No se pudo leer el token de {tokenFile} y SBRAIN_TOKEN no está definida.");
                token = null;
            }
        }
        if (token is { Length: 0 })
        {
            errors.Add("El token está vacío.");
        }
        return errors.Count > 0 ? null : new(url!, token, tokenFile, caFile, allowHttp, read, write, level);

        T Fail<T>(string message)
        {
            errors.Add($"{file}: {message}");
            return default!;
        }

        IReadOnlyList<string> Directories(YamlMappingNode node, string key)
        {
            if (!node.Children.TryGetValue(new YamlScalarNode(key), out var value))
            {
                return [];
            }
            if (value is not YamlSequenceNode sequence ||
                sequence.Children.Any(item => item is not YamlScalarNode { Value.Length: > 0 }))
            {
                errors.Add($"{file}: {key} debe ser una lista de carpetas.");
                return [];
            }
            var result = new List<string>();
            foreach (var item in sequence.Children.Cast<YamlScalarNode>())
            {
                if (!Path.IsPathFullyQualified(item.Value!))
                {
                    errors.Add($"{file}: {key} solo admite rutas absolutas.");
                    continue;
                }
                result.Add(LocalFiles.Resolve(item.Value!));
            }
            return result;
        }
    }

    private static string? Scalar(YamlMappingNode node, string key) =>
        node.Children.TryGetValue(new YamlScalarNode(key), out var value) && value is YamlScalarNode scalar
            ? scalar.Value : null;

    private static string Absolute(string path, string directory) =>
        Path.GetFullPath(Path.IsPathFullyQualified(path) ? path : Path.Combine(directory, path));
}
