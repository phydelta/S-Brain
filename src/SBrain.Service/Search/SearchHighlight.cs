using System.Text.RegularExpressions;

namespace SBrain.Service;

/// <summary>Trozo de un fragmento de resultado: texto plano y si es un término buscado.</summary>
public sealed record SnippetPart(string Text, bool Match);

/// <summary>
/// Resaltado de los términos de la consulta en el fragmento de un resultado (UI-026, SRCH-013). Trabaja sobre el
/// texto plano y devuelve trozos; la vista los escribe como texto (codificado) y marca solo los que coinciden, así que
/// el contenido del vault nunca se interpreta como HTML (SEC-036).
/// </summary>
public static partial class SearchHighlight
{
    public static IReadOnlyList<SnippetPart> Split(string snippet, string query)
    {
        var terms = Terms(query);
        if (snippet.Length == 0 || terms.Length == 0)
        {
            return snippet.Length == 0 ? [] : [new(snippet, false)];
        }
        var pattern = new Regex(string.Join('|', terms.Select(Regex.Escape)),
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        var parts = new List<SnippetPart>();
        var last = 0;
        try
        {
            foreach (Match match in pattern.Matches(snippet))
            {
                if (match.Index > last)
                {
                    parts.Add(new(snippet[last..match.Index], false));
                }
                parts.Add(new(match.Value, true));
                last = match.Index + match.Length;
            }
        }
        catch (RegexMatchTimeoutException)
        {
            return [new(snippet, false)];
        }
        if (last < snippet.Length)
        {
            parts.Add(new(snippet[last..], false));
        }
        return parts;
    }

    /// <summary>Palabras de la consulta (también las de una frase entre comillas), sin repetir y de mayor a menor
    /// para que una palabra larga gane a su prefijo.</summary>
    public static string[] Terms(string query) =>
        Words().Matches(query).Select(match => match.Value).Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(word => word.Length).ToArray();

    [GeneratedRegex(@"[\p{L}\p{N}]+", RegexOptions.CultureInvariant)]
    private static partial Regex Words();
}
