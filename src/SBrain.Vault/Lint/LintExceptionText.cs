using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.RepresentationModel;

namespace SBrain.Vault;

/// <summary>Añade una excepción de lint al texto de <c>vault.yaml</c> sin tocar el resto: conserva comentarios y formato.</summary>
internal static partial class LintExceptionText
{
    private static readonly JsonSerializerOptions Quoted = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <returns>El texto nuevo, o <c>null</c> si no se puede añadir con seguridad y hay que editarlo a mano.</returns>
    internal static string? Add(string yaml, VaultLintException exception)
    {
        var text = yaml.ReplaceLineEndings("\n");
        if (new VaultLoader().LoadText(text).Config is not { } before)
        {
            return null;
        }
        if (before.Lint?.Exceptions.Any(item => (item.Rule, item.Path, item.Item) == (exception.Rule, exception.Path, exception.Item)) == true)
        {
            return yaml; // Ya está aceptado: repetirlo no añade otra.
        }
        if (Insert(text, exception) is not { } result)
        {
            return null;
        }
        // La edición es sobre el texto: solo vale si al leerla cambia exactamente lo que se pide.
        var expected = (before.Lint?.Exceptions ?? []).Append(exception);
        return new VaultLoader().LoadText(result).Config is { } after && after.Lint is { } lint &&
            lint.Exceptions.SequenceEqual(expected) && after.Title == before.Title && after.Language == before.Language && after.Home == before.Home &&
            (after.Policy is null) == (before.Policy is null) ? result : null;
    }

    private static string? Insert(string text, VaultLintException exception)
    {
        var stream = GuardedYaml.Load(new StringReader(text));
        var root = (YamlMappingNode)stream.Documents[0].RootNode;
        if (root.Style == MappingStyle.Flow)
        {
            return null;
        }
        if (Child(root, "lint") is not YamlMappingNode lint)
        {
            return Append(text, "lint:\n  exceptions:\n" + Block(exception, "    "));
        }
        if (Child(lint, "exceptions") is not YamlSequenceNode exceptions)
        {
            return lint.Style == MappingStyle.Flow
                ? InsertAt(text, lint, $"{(lint.Children.Count > 0 ? ", " : "")}exceptions: [{Flow(exception)}]") : null;
        }
        if (exceptions.Style == SequenceStyle.Flow)
        {
            return InsertAt(text, exceptions, (exceptions.Children.Count > 0 ? ", " : "") + Flow(exception));
        }

        var lines = text.Split('\n').ToList();
        var end = Last(exceptions).End;
        var line = (int)(end.Column == 1 ? end.Line - 1 : end.Line);
        while (line > 0 && string.IsNullOrWhiteSpace(lines[line - 1]))
        {
            line--;
        }
        lines.Insert(line, Block(exception, new string(' ', (int)exceptions.Start.Column - 1)).TrimEnd('\n'));
        return string.Join('\n', lines);
    }

    private static YamlNode? Child(YamlMappingNode node, string key) =>
        node.Children.FirstOrDefault(pair => pair.Key is YamlScalarNode scalar && scalar.Value == key).Value;

    private static YamlNode Last(YamlNode node) => node switch
    {
        YamlSequenceNode { Style: not SequenceStyle.Flow, Children: [.., var last] } => Last(last),
        YamlMappingNode { Style: not MappingStyle.Flow, Children.Count: > 0 } mapping => Last(mapping.Children.Last().Value),
        _ => node
    };

    /// <summary>Inserta antes del cierre de una colección de flujo. El nodo solo sabe dónde empieza: su final lo da el evento
    /// que la cierra.</summary>
    private static string? InsertAt(string text, YamlNode collection, string value)
    {
        var parser = new Parser(new StringReader(text));
        var depth = 0;
        while (parser.MoveNext())
        {
            var item = parser.Current!;
            if (depth == 0 && (item is not (MappingStart or SequenceStart) || item.Start.Index != collection.Start.Index))
            {
                continue;
            }
            depth += item.NestingIncrease;
            if (depth == 0)
            {
                return text.Insert((int)item.Start.Index, value);
            }
        }
        return null;
    }

    private static string Append(string text, string block) =>
        text + (text.Length == 0 || text.EndsWith('\n') ? "" : "\n") + block;

    private static string Block(VaultLintException exception, string indent)
    {
        var fields = Fields(exception).ToArray();
        return string.Concat(fields.Select((field, index) => $"{indent}{(index == 0 ? "- " : "  ")}{field}\n"));
    }

    private static string Flow(VaultLintException exception) => "{" + string.Join(", ", Fields(exception)) + "}";

    private static IEnumerable<string> Fields(VaultLintException exception)
    {
        yield return $"rule: {exception.Rule}";
        yield return $"path: {Scalar(exception.Path)}";
        if (exception.Item is { } item)
        {
            yield return $"item: {Scalar(item)}";
        }
        yield return $"reason: {Scalar(exception.Reason)}";
    }

    // Una cadena JSON es una cadena YAML entre comillas dobles.
    private static string Scalar(string value) => Plain().IsMatch(value) ? value : JsonSerializer.Serialize(value, Quoted);

    [GeneratedRegex(@"\A[a-z]+[a-z0-9]*[-/][a-z0-9./-]*[a-z0-9]\z", RegexOptions.CultureInvariant)]
    private static partial Regex Plain();
}
