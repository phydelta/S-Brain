namespace SBrain.Service;

/// <summary>Órdenes de formato de la barra del editor (UI-032).</summary>
public enum MarkdownFormatKind { Bold, Italic, Link, Wikilink, Mermaid, Table }

/// <summary>
/// Qué hace cada botón de formato: envolver la selección entre dos marcas o insertar un fragmento en el cursor. Son
/// datos para que el editor los aplique con <c>WrapSelectionAsync</c> o <c>InsertAsync</c>; el texto resultante es
/// Markdown de §6.4 (el wikilink y el bloque Mermaid son los del proyecto).
/// </summary>
public sealed record MarkdownFormat(string? Before, string? After, string? Insert)
{
    public static MarkdownFormat For(MarkdownFormatKind kind) => kind switch
    {
        MarkdownFormatKind.Bold => new("**", "**", null),
        MarkdownFormatKind.Italic => new("*", "*", null),
        MarkdownFormatKind.Link => new("[", "](https://)", null),
        MarkdownFormatKind.Wikilink => new("[[", "]]", null),
        MarkdownFormatKind.Mermaid => new(null, null, "\n```mermaid\nflowchart TD\n    A[Inicio] --> B[Fin]\n```\n"),
        MarkdownFormatKind.Table => new(null, null, "\n| Columna 1 | Columna 2 |\n| --- | --- |\n|  |  |\n"),
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };
}
