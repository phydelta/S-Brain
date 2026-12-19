using System.Text;
using System.Text.RegularExpressions;
using SBrain.Vault;

namespace SBrain.Service;

/// <summary>Trozo de un fragmento de resultado: texto plano y si es un término buscado.</summary>
public sealed record SnippetPart(string Text, bool Match);

/// <summary>
/// Resaltado de los términos de la consulta en el fragmento de un resultado (UI-026, SRCH-013). Como el motor de
/// búsqueda, no distingue mayúsculas ni acentos: «pulgon» marca «pulgón». Trabaja sobre el texto plano y devuelve trozos; la vista los escribe como texto (codificado) y marca solo los que coinciden, así que
/// el contenido del vault nunca se interpreta como HTML (SEC-036).
/// </summary>
public static partial class SearchHighlight
{
    public static IReadOnlyList<SnippetPart> Split(string snippet, string query)
    {
        var terms = Terms(query).Select(SearchText.Normalize).Where(term => term.Length > 0)
            .Distinct(StringComparer.Ordinal).OrderByDescending(term => term.Length).ToArray();
        if (snippet.Length == 0 || terms.Length == 0)
        {
            return snippet.Length == 0 ? [] : [new(snippet, false)];
        }
        var (folded, origins) = Fold(snippet);
        var pattern = new Regex(string.Join('|', terms.Select(Regex.Escape)), RegexOptions.CultureInvariant,
            TimeSpan.FromSeconds(1));
        var parts = new List<SnippetPart>();
        var last = 0;
        try
        {
            foreach (Match match in pattern.Matches(folded))
            {
                var from = origins[match.Index];
                // Hasta el siguiente carácter de origen distinto: un carácter que se pliega en varios queda entero, y una
                // marca combinante suelta tras la coincidencia (texto en forma descompuesta) queda dentro del resaltado.
                var end = match.Index + match.Length;
                while (end < folded.Length && origins[end] == origins[end - 1])
                {
                    end++;
                }
                var to = end < folded.Length ? origins[end] : snippet.Length;
                if (from < last)
                {
                    continue;
                }
                if (from > last)
                {
                    parts.Add(new(snippet[last..from], false));
                }
                parts.Add(new(snippet[from..to], true));
                last = to;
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

    /// <summary>
    /// El fragmento plegado como lo pliega el índice (<see cref="SearchText.Normalize"/>: minúsculas y sin diacríticos,
    /// SRCH-013) y, para cada carácter plegado, dónde empieza en el original su carácter de origen. Se pliega carácter a
    /// carácter, así que cada coincidencia sobre el texto plegado se traduce a un trozo exacto del original.
    /// </summary>
    private static (string Folded, int[] Origins) Fold(string snippet)
    {
        var folded = new StringBuilder(snippet.Length);
        var origins = new List<int>(snippet.Length);
        var index = 0;
        foreach (var rune in snippet.EnumerateRunes())
        {
            var piece = SearchText.Normalize(rune.ToString());
            folded.Append(piece);
            origins.AddRange(Enumerable.Repeat(index, piece.Length));
            index += rune.Utf16SequenceLength;
        }
        return (folded.ToString(), origins.ToArray());
    }

    /// <summary>Palabras de la consulta, con la misma definición de palabra que el analizador del índice
    /// (<c>SearchText</c>): una consulta en forma descompuesta no se parte en sus marcas. Palabras de la consulta (también las de una frase entre comillas), sin repetir y de mayor a menor
    /// para que una palabra larga gane a su prefijo.</summary>
    public static string[] Terms(string query) =>
        Words().Matches(query).Select(match => match.Value).Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(word => word.Length).ToArray();

    [GeneratedRegex(@"[\p{L}\p{N}\p{Co}][\p{L}\p{N}\p{Co}\p{M}]*", RegexOptions.CultureInvariant)]
    private static partial Regex Words();
}
