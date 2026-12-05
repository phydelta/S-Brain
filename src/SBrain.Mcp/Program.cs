using Microsoft.Extensions.Logging.Abstractions;
using ModelContextProtocol.Server;
using SBrain.Mcp;

return await AdapterProgram.RunAsync(args, Console.Out, Console.Error, Environment.GetEnvironmentVariable,
    CancellationToken.None);

namespace SBrain.Mcp
{
    internal static class AdapterProgram
    {
        private const string Usage = "Uso: sbrain-mcp [check] [--config <ruta de mcp.yaml>]";

        internal static async Task<int> RunAsync(string[] args, TextWriter output, TextWriter error,
            Func<string, string?> environment, CancellationToken cancellationToken)
        {
            var check = false;
            string? config = null;
            for (var i = 0; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "check" when !check:
                        check = true;
                        break;
                    case "--config" when i + 1 < args.Length && config is null:
                        config = args[++i];
                        break;
                    case "--version":
                        await output.WriteLineAsync($"sbrain-mcp {AdapterVersion.System} (contrato MCP {ToolCatalog.ContractVersion})");
                        return 0;
                    default:
                        await error.WriteLineAsync(Usage);
                        return 2;
                }
            }
            config = Path.GetFullPath(config ?? Path.Combine(AdapterOptions.DefaultDirectory(), "mcp.yaml"));
            return check
                ? await CheckAsync(config, output, environment, cancellationToken)
                : await ServeAsync(config, error, environment, cancellationToken);
        }

        private static async Task<int> ServeAsync(string config, TextWriter error, Func<string, string?> environment,
            CancellationToken cancellationToken)
        {
            var errors = new List<string>();
            var options = AdapterOptions.Load(config, environment, errors);
            if (options is null)
            {
                foreach (var message in errors)
                {
                    await error.WriteLineAsync(message);
                }
                await error.WriteLineAsync("La configuración no es válida; ejecute «sbrain-mcp check».");
                return 1;
            }
            var log = new AdapterLog(error, options.LogLevel);
            WarnTokenPermissions(options, environment, log.Warning);
            using var http = ServiceClient.CreateHttp(options);
            var adapter = new McpAdapter(new ServiceClient(http), new LocalFiles(options), log);
            string? serviceVersion = null;
            using (var probe = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                probe.CancelAfter(TimeSpan.FromSeconds(5));
                try
                {
                    var (failure, version) = await adapter.CheckServiceAsync(probe.Token);
                    serviceVersion = version;
                    if (failure is not null)
                    {
                        log.Warning($"Servicio no disponible al arrancar: {failure.Error!["error"]!["message"]}");
                    }
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    log.Warning("El servicio no respondió al arrancar; se reintentará en cada llamada.");
                }
            }
            var transport = new StdioServerTransport("s-brain", NullLoggerFactory.Instance);
            await using var server = McpServer.Create(transport, adapter.CreateOptions(McpAdapter.Instructions(serviceVersion)),
                NullLoggerFactory.Instance);
            log.Info($"sbrain-mcp {AdapterVersion.System} atendiendo por stdio ({options.ServiceUrl}).");
            await server.RunAsync(cancellationToken);
            return 0;
        }

        /// <summary><c>sbrain-mcp check</c>: configuración, conexión, certificado, versión y token (DEP-036).</summary>
        internal static async Task<int> CheckAsync(string config, TextWriter output, Func<string, string?> environment,
            CancellationToken cancellationToken)
        {
            var errors = new List<string>();
            var options = AdapterOptions.Load(config, environment, errors);
            if (options is null)
            {
                await output.WriteLineAsync($"[FALLO] Configuración {config}");
                foreach (var message in errors)
                {
                    await output.WriteLineAsync("        " + message);
                }
                return 1;
            }
            await output.WriteLineAsync($"[OK]    Configuración {config}");
            WarnTokenPermissions(options, environment, message => output.WriteLine("[AVISO] " + message));
            using var http = ServiceClient.CreateHttp(options);
            var client = new ServiceClient(http);
            var adapter = new McpAdapter(client, new LocalFiles(options), new AdapterLog(TextWriter.Null, "error"));
            var (failure, version) = await adapter.CheckServiceAsync(cancellationToken);
            if (failure is not null)
            {
                await output.WriteLineAsync($"[FALLO] Conexión, certificado y versión de {options.ServiceUrl}: " +
                    failure.Error!["error"]!["message"]);
                return 1;
            }
            await output.WriteLineAsync($"[OK]    Conexión y certificado de {options.ServiceUrl} (servicio {version}, API compatible)");
            var vaults = await client.PostAsync("ops/list_vaults", new(), cancellationToken);
            if (vaults.Error is not null)
            {
                await output.WriteLineAsync("[FALLO] Token: " + vaults.Error["error"]!["message"]);
                return 1;
            }
            await output.WriteLineAsync("[OK]    Token aceptado por el servicio");
            return 0;
        }

        private static void WarnTokenPermissions(AdapterOptions options, Func<string, string?> environment,
            Action<string> warn)
        {
            if (OperatingSystem.IsWindows() || !string.IsNullOrWhiteSpace(environment("SBRAIN_TOKEN")) ||
                !File.Exists(options.TokenFile))
            {
                return;
            }
            var mode = File.GetUnixFileMode(options.TokenFile);
            if ((mode & (UnixFileMode.GroupRead | UnixFileMode.OtherRead)) != 0)
            {
                warn($"El fichero del token {options.TokenFile} lo pueden leer otros usuarios; restrinja sus permisos (chmod 600).");
            }
        }
    }
}
