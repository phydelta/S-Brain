using System.Text;
using System.Text.RegularExpressions;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace SBrain.Service.Reading;

/// <summary>
/// Filtra la definición de un bloque Mermaid antes de dárselo al componente de Ph4Blazor (DIAG-016): las directivas y la
/// configuración escritas dentro de un bloque NO DEBEN poder relajar la seguridad ni el modo de render.
/// <para>
/// El componente fija <c>securityLevel: 'strict'</c>, pero no admite configuración propia: no aplica la lista
/// <c>secure</c> ni <c>htmlLabels: false</c> de <c>Engine/config.mjs</c>. Por eso S-Brain retira del texto lo que Mermaid
/// leería como configuración: toda directiva <c>%%{ … }%%</c> y todo el frontmatter salvo <c>title</c>.
/// </para>
/// <para>
/// Esta clase existe solo por DIAG-016 y se retirará cuando Ph4Blazor admita la configuración segura.
/// </para>
/// </summary>
public static class MermaidDefinitionFilter
{
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromSeconds(2);

    // Mermaid reconoce la directiva sin exigir el cierre: sin «}%%» llega hasta el final del texto. Las letras no cuentan
    // (la apertura y el cierre no tienen), así que no hay nada que distinguir entre mayúsculas y minúsculas.
    private static readonly Regex Directive = new(@"%%\{.*?(?:\}%%|\z)",
        RegexOptions.Singleline | RegexOptions.CultureInvariant, RegexTimeout);

    private static readonly Regex FrontmatterOpening = new(@"\A\s*---[ \t]*(?:\r\n|\n|\r)",
        RegexOptions.CultureInvariant, RegexTimeout);

    private static readonly Regex FrontmatterClosing = new(@"\A---[ \t]*\z",
        RegexOptions.CultureInvariant, RegexTimeout);

    /// <summary>
    /// Devuelve la definición sin directivas <c>%%{ … }%%</c> (aunque ocupen varias líneas) y con el frontmatter reducido a
    /// su <c>title</c>, si es un escalar, o sin frontmatter si no lo es. El resto del texto no se modifica. Nunca lanza: ante
    /// un frontmatter que no se puede interpretar lo descarta entero.
    /// </summary>
    public static string Strip(string source)
    {
        if (string.IsNullOrEmpty(source))
        {
            return source ?? "";
        }
        try
        {
            // Quitar una directiva puede dejar al descubierto otra (%%%%{a}%%{b}%%) o dejar un frontmatter al principio, así
            // que se repite hasta que el texto deja de cambiar. Cada vuelta que cambia algo acorta o normaliza el texto.
            var current = source;
            for (var round = 0; round < 64; round++)
            {
                var next = Pass(current);
                if (string.Equals(next, current, StringComparison.Ordinal))
                {
                    return next;
                }
                current = next;
            }
            // Entrada patológica que no converge: ante la duda no se dibuja nada.
            return "";
        }
        catch (RegexMatchTimeoutException)
        {
            return "";
        }
    }

    private static string Pass(string text)
    {
        var (title, body, hasFrontmatter) = SplitFrontmatter(text);
        body = StripDirectives(body);
        if (!hasFrontmatter)
        {
            return body;
        }
        title = title is null ? null : StripDirectives(title);
        return string.IsNullOrWhiteSpace(title) ? body : $"---\ntitle: {Quote(title)}\n---\n{body}";
    }

    private static string StripDirectives(string text)
    {
        while (true)
        {
            var next = Directive.Replace(text, "");
            if (next.Length == text.Length)
            {
                return next;
            }
            text = next;
        }
    }

    /// <summary>Separa el frontmatter inicial, si lo hay y está cerrado, y devuelve su <c>title</c> escalar y el resto.</summary>
    private static (string? Title, string Body, bool HasFrontmatter) SplitFrontmatter(string text)
    {
        var opening = FrontmatterOpening.Match(text);
        if (!opening.Success)
        {
            return (null, text, false);
        }
        var position = opening.Index + opening.Length;
        var start = position;
        while (position <= text.Length)
        {
            var end = text.IndexOfAny(['\r', '\n'], position);
            var lineEnd = end < 0 ? text.Length : end;
            if (FrontmatterClosing.IsMatch(text.AsSpan(position, lineEnd - position).ToString()))
            {
                var next = end < 0 ? text.Length : end + (text[end] == '\r' && end + 1 < text.Length && text[end + 1] == '\n' ? 2 : 1);
                return (ReadTitle(text[start..position]), text[next..], true);
            }
            if (end < 0)
            {
                break;
            }
            position = end + (text[end] == '\r' && end + 1 < text.Length && text[end + 1] == '\n' ? 2 : 1);
        }
        // Sin cierre no es frontmatter para Mermaid: el texto se deja como está.
        return (null, text, false);
    }

    private static string? ReadTitle(string yaml)
    {
        try
        {
            var stream = new YamlStream();
            stream.Load(new StringReader(yaml));
            if (stream.Documents.Count == 0 || stream.Documents[0].RootNode is not YamlMappingNode map)
            {
                return null;
            }
            foreach (var (key, value) in map.Children)
            {
                if (key is YamlScalarNode { Value: "title" } && value is YamlScalarNode scalar && scalar.Value is { } title)
                {
                    var isNull = scalar.Style == ScalarStyle.Plain &&
                        title is "" or "~" or "null" or "Null" or "NULL";
                    return isNull ? null : title;
                }
            }
            return null;
        }
        catch (Exception error) when (error is YamlException or InvalidOperationException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>Cadena YAML entre comillas dobles: escapa la barra, la comilla y los caracteres de control.</summary>
    private static string Quote(string value)
    {
        var quoted = new StringBuilder(value.Length + 2).Append('"');
        foreach (var character in value)
        {
            switch (character)
            {
                case '\\': quoted.Append("\\\\"); break;
                case '"': quoted.Append("\\\""); break;
                case '\n': quoted.Append("\\n"); break;
                case '\r': quoted.Append("\\r"); break;
                case '\t': quoted.Append("\\t"); break;
                case < ' ' or (char)0x7f or (char)0x85 or (char)0x2028 or (char)0x2029:
                    quoted.Append("\\u").Append(((int)character).ToString("x4"));
                    break;
                default: quoted.Append(character); break;
            }
        }
        return quoted.Append('"').ToString();
    }
}
