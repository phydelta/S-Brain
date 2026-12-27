using System.Globalization;
using Microsoft.Extensions.Localization;
using Phydelta.Ph4Blazor.Integrations.CodeEditor;
using SBrain.Vault;

namespace SBrain.Service;

public enum EditorIssueSeverity { Error, Warning }

/// <summary>
/// Un problema de la página en el editor, colocado en una línea del texto (UI-037). <see cref="Field"/> es el campo del
/// frontmatter al que pertenece (<c>title</c>, <c>sources</c>…) o <c>null</c> si es del cuerpo o de la página entera, y
/// permite al formulario mostrarlo junto a su campo además de en el margen.
/// </summary>
/// <param name="Line">Línea del texto completo, desde 1; <c>null</c> solo para lo que no está en el texto (la descripción).</param>
public sealed record EditorIssue(int? Line, int? Column, string Message, string Code, EditorIssueSeverity Severity,
    string? Field = null);

/// <summary>
/// Traduce los diagnósticos del núcleo (<see cref="PageDiagnostic"/>) a líneas y columnas del texto del editor. El
/// núcleo da posición solo a los del cuerpo (enlaces, bloques Mermaid); los del frontmatter se colocan en la línea de su
/// clave, y lo demás en la primera línea.
/// </summary>
public static class EditorIssues
{
    private static readonly HashSet<string> FrontmatterFields = new(StringComparer.Ordinal)
    {
        "type", "title", "summary", "lang", "source", "engine", "sources", "based_on", "tags", "extra"
    };

    /// <summary>Todos los diagnósticos a la vez (UI-037), ordenados por línea, columna y gravedad.</summary>
    public static IReadOnlyList<EditorIssue> Map(string markdown, IEnumerable<PageDiagnostic> diagnostics)
    {
        ArgumentNullException.ThrowIfNull(markdown);
        ArgumentNullException.ThrowIfNull(diagnostics);
        var keys = FrontmatterText.KeyLines(markdown);
        var lineCount = markdown.Count(character => character == '\n') + 1;
        return diagnostics.Select(diagnostic =>
            {
                var isKey = FrontmatterFields.Contains(diagnostic.Field);
                var field = isKey ? diagnostic.Field : null;
                var line = diagnostic.Line ?? (field is not null && keys.TryGetValue(field, out var keyLine) ? keyLine : 1);
                var column = diagnostic.Column ?? 1;
                return new EditorIssue(Math.Clamp(line, 1, lineCount), Math.Max(column, 1), diagnostic.Message,
                    diagnostic.Code, diagnostic.Severity == PageDiagnosticSeverity.Error
                        ? EditorIssueSeverity.Error : EditorIssueSeverity.Warning, field);
            })
            .OrderBy(issue => issue.Line).ThenBy(issue => issue.Column).ThenBy(issue => issue.Severity)
            .ThenBy(issue => issue.Code, StringComparer.Ordinal).ToArray();
    }

    /// <summary>Texto de un problema en el idioma de la interfaz (UI-008). El núcleo los redacta en español; en otro idioma se
    /// traducen por su código y, si no lo conoce, se deja el original.</summary>
    public static string Message(this IStringLocalizer<EditingTexts> text, EditorIssue issue)
    {
        if (CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "es" ||
            text["Issue_" + issue.Code] is not { ResourceNotFound: false } known)
        {
            return issue.Message;
        }
        return issue.Field is null ? known.Value : $"{issue.Field}: {known.Value}";
    }

    /// <summary>Marcas del margen del editor para los problemas que están en el texto.</summary>
    public static IReadOnlyList<CodeDiagnostic> ToMargin(IEnumerable<EditorIssue> issues, IStringLocalizer<EditingTexts>? text = null) =>
        [.. issues.Where(issue => issue.Line is not null).Select(issue => new CodeDiagnostic(issue.Line!.Value,
            issue.Column ?? 1, text is null ? issue.Message : text.Message(issue), issue.Severity == EditorIssueSeverity.Error
                ? CodeDiagnosticSeverity.Error : CodeDiagnosticSeverity.Warning))];
}
