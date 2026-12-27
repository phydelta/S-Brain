using Phydelta.Ph4Blazor;

namespace SBrain.Service.Components.Lint;

/// <summary>Orden y color de las severidades del lint, iguales en todas las vistas.</summary>
internal static class Severity
{
    internal static readonly string[] All = ["error", "warning", "info"];

    internal static int OrderOf(string severity) => Array.IndexOf(All, severity) is var index and >= 0 ? index : All.Length;

    internal static Color ColorOf(string severity) => severity switch
    {
        "error" => Color.Danger,
        "warning" => Color.Warning,
        _ => Color.Secondary
    };
}
