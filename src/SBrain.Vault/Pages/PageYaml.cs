using System.Text;
using System.Text.RegularExpressions;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.RepresentationModel;

namespace SBrain.Vault;

internal static partial class PageYaml
{
    private const int MaxExtraNesting = 256;
    private static readonly TagName TextTag = new("tag:yaml.org,2002:str");

    // Resolución de escalares implícitos del esquema Core de YAML 1.2.
    [GeneratedRegex(@"\A(?:|~|null|Null|NULL|true|True|TRUE|false|False|FALSE|[+-]?[0-9]+|0o[0-7]+|0x[0-9a-fA-F]+|[+-]?(?:\.[0-9]+|[0-9]+(?:\.[0-9]*)?)(?:[eE][+-]?[0-9]+)?|[+-]?\.(?:inf|Inf|INF)|\.(?:nan|NaN|NAN))\z",
        RegexOptions.CultureInvariant)]
    private static partial Regex NonStringPattern();

    internal static Dictionary<string, Field> Read(string yaml, Action<string, string, string> error, out bool complete)
    {
        complete = false;
        var parser = new Parser(new StringReader(yaml));
        var fields = new Dictionary<string, Field>(StringComparer.Ordinal);
        var currentField = "$";
        try
        {
            parser.Consume<StreamStart>();
            if (!parser.TryConsume<DocumentStart>(out _) || !parser.TryConsume<MappingStart>(out var root))
            {
                error("$", "El frontmatter debe ser un mapa YAML 1.2.", "invalid_type");
                return fields;
            }

            CheckFeatures([root], "$", error);
            while (!parser.TryConsume<MappingEnd>(out _))
            {
                currentField = "$";
                var key = ReadNode(parser);
                var name = key[0] is Scalar scalar && IsString(scalar) ? scalar.Value : null;
                currentField = name ?? "$";
                parser.MoveNext();
                var value = ReadNode(parser);
                CheckFeatures(key, currentField, error);
                var valueHasFeatures = CheckFeatures(value, currentField, error);
                if (name is null)
                {
                    error("$", "Las claves del frontmatter deben ser texto.", "invalid_key");
                }
                else
                {
                    string? extra = null;
                    if (name == "extra" && value[0] is MappingStart mapping && !valueHasFeatures)
                    {
                        if (ValidateExtra(value, error))
                        {
                            extra = ExtractExtra(yaml, key[^1].End, mapping, value[^1].End);
                        }
                    }

                    currentField = "$";
                    parser.MoveNext();

                    if (!fields.TryAdd(name, new Field(value, extra)))
                    {
                        error(name, $"La clave '{name}' está repetida.", "duplicate_field");
                    }
                }
            }

            currentField = "$";
            parser.Consume<DocumentEnd>();
            parser.Consume<StreamEnd>();
            complete = true;
        }
        // El analizador léxico de YamlDotNet lanza InvalidOperationException (no YamlException)
        // ante, por ejemplo, una lista de flujo sin cerrar.
        catch (Exception ex) when (ex is YamlException or InvalidOperationException)
        {
            error(currentField, $"YAML inválido: {ex.Message}", "invalid_yaml");
        }

        return fields;
    }

    internal static bool IsString(Scalar scalar) =>
        scalar.Style != ScalarStyle.Plain || !NonStringPattern().IsMatch(scalar.Value);

    internal static void AppendString(StringBuilder text, string value, bool flow = false)
    {
        if (CanWritePlain(value, flow))
        {
            text.Append(value);
            return;
        }

        text.Append('"');
        foreach (var c in value)
        {
            switch (c)
            {
                case '"': text.Append("\\\""); break;
                case '\\': text.Append("\\\\"); break;
                case '\t': text.Append("\\t"); break;
                case '\r': text.Append("\\r"); break;
                case '\n': text.Append("\\n"); break;
                default:
                    if (RequiresEscape(c))
                    {
                        text.Append("\\u").Append(((int)c).ToString("X4", System.Globalization.CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        text.Append(c);
                    }

                    break;
            }
        }

        text.Append('"');
    }

    internal static int NodeEnd(IReadOnlyList<ParsingEvent> events, int start)
    {
        var depth = 0;
        do
        {
            depth += events[start++].NestingIncrease;
        }
        while (depth > 0);

        return start;
    }

    private static List<ParsingEvent> ReadNode(IParser parser)
    {
        var result = new List<ParsingEvent>();
        var depth = 0;
        do
        {
            if (parser.Current is not (NodeEvent or MappingEnd or SequenceEnd or AnchorAlias))
            {
                throw new YamlException("Se esperaba un valor YAML.");
            }

            result.Add(parser.Current);
            depth += parser.Current.NestingIncrease;
            if (depth > 0)
            {
                parser.MoveNext();
            }
        }
        while (depth > 0);

        return result;
    }

    private static bool CheckFeatures(
        IEnumerable<ParsingEvent> nodes, string field, Action<string, string, string> error)
    {
        var found = false;
        foreach (var node in nodes)
        {
            if (node is AnchorAlias || node is NodeEvent n && (!n.Anchor.IsEmpty || !n.Tag.IsEmpty))
            {
                error(field, "No se permiten anclas, alias ni etiquetas explícitas.", "invalid_yaml_feature");
                found = true;
            }
        }

        return found;
    }

    private static bool ValidateExtra(List<ParsingEvent> nodes, Action<string, string, string> error)
    {
        var depth = 0;
        foreach (var node in nodes)
        {
            depth += node.NestingIncrease;
            if (depth > MaxExtraNesting)
            {
                error("extra", "El mapa YAML supera la profundidad de lectura admitida.", "invalid_yaml");
                return false;
            }
        }

        // El modelo de representación comprueba las claves duplicadas. Etiqueta los textos
        // en esa comprobación para distinguir, por ejemplo, la clave true de la clave "true".
        try
        {
            using var events = ExtraEvents(nodes).GetEnumerator();
            // YamlDotNet cuenta además como nivel el texto más interior.
            new YamlStream { MaxDepth = MaxExtraNesting + 1 }.Load(new EventParser(events));
            return true;
        }
        catch (YamlException ex)
        {
            error("extra", $"Mapa YAML inválido: {ex.Message}", "invalid_yaml");
            return false;
        }
    }

    private static IEnumerable<ParsingEvent> ExtraEvents(List<ParsingEvent> nodes)
    {
        yield return new StreamStart();
        yield return new DocumentStart();
        foreach (var node in nodes)
        {
            yield return node is Scalar scalar && IsString(scalar)
                ? new Scalar(scalar.Anchor, TextTag, scalar.Value, scalar.Style, false, false, scalar.Start, scalar.End)
                : node;
        }

        yield return new DocumentEnd(isImplicit: true);
        yield return new StreamEnd();
    }

    private static string ExtractExtra(string yaml, Mark keyEnd, MappingStart mapping, Mark end)
    {
        var startIndex = checked((int)mapping.Start.Index);
        var endIndex = checked((int)end.Index);
        if (mapping.Style == MappingStyle.Flow)
        {
            // YamlDotNet coloca ambos extremos de la marca final en el cierre '}'.
            return " " + yaml[startIndex..(endIndex + 1)];
        }

        var endLine = LineStart(yaml, endIndex);
        if (yaml.AsSpan(endLine, endIndex - endLine).Trim(' ').IsEmpty)
        {
            endIndex = endLine;
        }

        // Conserva el mapa de bloque, incluidos sus comentarios y el sangrado de los escalares.
        var startLine = LineStart(yaml, startIndex);
        var colon = checked((int)keyEnd.Index);
        while (colon < startLine && IsYamlBlank(yaml[colon]))
        {
            colon++;
        }

        return colon < startLine && yaml[colon] == ':'
            ? yaml[(colon + 1)..endIndex]
            : "\n" + new string(' ', checked((int)mapping.Start.Column - 1)) + yaml[startIndex..endIndex];
    }

    private static int LineStart(string text, int index) =>
        index == 0 ? 0 : text.LastIndexOf('\n', index - 1) + 1;

    private static bool CanWritePlain(string value, bool flow)
    {
        if (NonStringPattern().IsMatch(value) || IsYamlBlank(value[0]) || IsYamlBlank(value[^1]) ||
            ",[]{}#&*!|>'\"%@`".Contains(value[0]) ||
            value[0] is '-' or '?' or ':' && (value.Length == 1 || IsYamlBlank(value[1])))
        {
            return false;
        }

        for (var i = 0; i < value.Length; i++)
        {
            var c = value[i];
            if (RequiresEscape(c) ||
                (c == ':' && (i == value.Length - 1 || IsYamlBlank(value[i + 1]))) ||
                (c == '#' && i > 0 && IsYamlBlank(value[i - 1])) ||
                (flow && c is '[' or ']' or '{' or '}' or ','))
            {
                return false;
            }
        }

        return true;
    }

    private static bool RequiresEscape(char c) =>
        c != '\t' && (char.IsControl(c) || c is '\u2028' or '\u2029' or '\uFEFF' or '\uFFFE' or '\uFFFF');

    private static bool IsYamlBlank(char c) => c is ' ' or '\t';

    private sealed class EventParser(IEnumerator<ParsingEvent> events) : IParser
    {
        public ParsingEvent? Current { get; private set; }

        public bool MoveNext()
        {
            var hasNext = events.MoveNext();
            Current = hasNext ? events.Current : null;
            return hasNext;
        }
    }

    internal sealed record Field(List<ParsingEvent> Events, string? Extra);
}
