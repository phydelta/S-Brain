using Phydelta.Ph4Blazor;

namespace SBrain.Service;

/// <summary>Estilo «tinta y marcador» de la web (UI-073, UI-074; docs/estilo-web.md): una paleta y una tipografía, como
/// variantes de tema de Ph4Blazor.</summary>
internal static class WebTheme
{
    internal const string Variant = "tinta";

    /// <summary>Clave de localStorage y cookie del tema, que guardan también si la navegación está oculta (UI-076). No es la
    /// de Ph4Blazor por defecto: lo que guardó en ella la 1.0 fija «sin paleta».</summary>
    internal const string StorageKey = "sbrain-theme";

    internal static void Configure(Ph4BlazorOptions options)
    {
        options.Palettes.Add(new ThemeVariant(Variant, "Tinta y marcador", "theme/tinta.css"));
        options.Typographies.Add(new ThemeVariant(Variant, "Literata e Inter", "theme/tipografia.css"));
        options.ThemeStorageKey = StorageKey;
        // Sin elegir, manda el sistema operativo.
        options.DefaultTheme = ThemeSettings.Default with { ColorScheme = ColorScheme.Auto, Palette = Variant, Typography = Variant };
    }
}
