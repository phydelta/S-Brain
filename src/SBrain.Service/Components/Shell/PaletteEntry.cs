namespace SBrain.Service.Components.Shell;

/// <summary>Acción del buscador rápido que no es un enlace.</summary>
public enum PaletteAction
{
    None,
    ShowShortcuts,
    NewPage
}

/// <summary>Elemento del buscador rápido: un destino (<see cref="Href"/>) o una acción.</summary>
/// <param name="Page">La página, si el destino lo es: se puede abrir al lado (UI-067).</param>
public sealed record PaletteEntry(string Text, string? Detail, string? Href, PaletteAction Action = PaletteAction.None,
    (string Vault, string Slug)? Page = null);
