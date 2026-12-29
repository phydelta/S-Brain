namespace SBrain.Service;

/// <summary>
/// Órdenes para instalar el proceso MCP en cada sistema (DEP-034, DEP-035): PowerShell en Windows y sh en los demás. El
/// token nunca forma parte de una orden, para que no quede en el historial de la consola: se pide al ejecutarla. La de
/// <c>mcp.yaml</c> falla si el fichero ya existe, en lugar de perder su configuración.
/// </summary>
internal sealed record McpSetup(string Install, string Config, string Token, string Check, string Register)
{
    public static McpSetup For(McpPlatform platform, string serviceUrl)
    {
        var url = serviceUrl.TrimEnd('/');
        string[] yaml = url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            ? [$"service_url: \"{url}\"", "allow_http: true"]
            : [$"service_url: \"{url}\""];
        if (platform.Windows)
        {
            const string program = "\"$env:LOCALAPPDATA\\Programs\\S-Brain\\sbrain-mcp.exe\"";
            return new(
                Lines("New-Item -ItemType Directory -Force \"$env:LOCALAPPDATA\\Programs\\S-Brain\", \"$env:APPDATA\\S-Brain\" | Out-Null",
                    $"Move-Item -Force \"$env:USERPROFILE\\Downloads\\sbrain-mcp.exe\" {program}",
                    $"Unblock-File {program}",
                    $"(Get-FileHash {program}).Hash.ToLower()"),
                $"New-Item \"$env:APPDATA\\S-Brain\\mcp.yaml\" -Value \"{string.Join("`n", yaml).Replace("\"", "`\"")}`n\"",
                "Set-Content \"$env:APPDATA\\S-Brain\\token\" (Read-Host \"Token\")",
                $"& {program} check",
                $"claude mcp add --scope user s-brain -- {program}");
        }
        const string binary = "\"$HOME/.local/bin/sbrain-mcp\"";
        var folder = platform.MacOS ? "$HOME/Library/Application Support/S-Brain" : "${XDG_CONFIG_HOME:-$HOME/.config}/s-brain";
        var downloads = platform.MacOS ? "$HOME/Downloads" : "$(xdg-user-dir DOWNLOAD 2>/dev/null || echo ~/Downloads)";
        string[] install =
        [
            $"mkdir -p \"$HOME/.local/bin\" \"{folder}\"",
            $"mv \"{downloads}/sbrain-mcp\" {binary}",
            $"chmod 755 {binary}",
            // El ejecutable no va firmado por un desarrollador identificado (ADR-0106).
            .. platform.MacOS ? [$"xattr -d com.apple.quarantine {binary}"] : Array.Empty<string>(),
            platform.MacOS ? $"shasum -a 256 {binary}" : $"sha256sum {binary}"
        ];
        return new(
            Lines(install),
            $"(set -C; printf '%s\\n' {string.Join(' ', yaml.Select(line => $"'{line}'"))} > \"{folder}/mcp.yaml\")",
            $"(umask 077; printf 'Token: '; read -rs t; printf '%s\\n' \"$t\" > \"{folder}/token\")",
            $"{binary} check",
            $"claude mcp add --scope user s-brain -- {binary}");
    }

    private static string Lines(params string[] lines) => string.Join('\n', lines);
}
