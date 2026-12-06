namespace SBrain.Service.Components.Shell;

/// <summary>Acción de la paleta de órdenes que no es un enlace.</summary>
public enum PaletteAction
{
    None,
    ShowShortcuts,
    NewPage
}

/// <summary>Elemento de la paleta de órdenes: un destino (<see cref="Href"/>) o una acción.</summary>
public sealed record PaletteEntry(string Text, string? Detail, string? Href, PaletteAction Action = PaletteAction.None);
