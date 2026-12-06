using SBrain.Vault;
using YamlDotNet.Core.Events;

namespace SBrain.Service;

/// <summary>
/// Valores del formulario de frontmatter (UI-034). Es una copia editable de lo que dice el bloque YAML del texto:
/// los campos conservan lo que hay aunque el tipo elegido no los admita, para que el formulario pueda señalarlo y el
/// propietario decidir (no se pierden datos al cambiar de tipo).
/// </summary>
public sealed class FrontmatterDraft
{
    /// <summary>Claves cerradas del tipo (§6.3.7), en minúscula.</summary>
    public static readonly IReadOnlyList<string> Types = ["entity", "concept", "source", "synthesis", "diagram"];

    /// <summary>Idiomas admitidos de una página.</summary>
    public static readonly IReadOnlyList<string> Languages = ["es", "en"];

    public string? Type { get; set; }
    public string? Title { get; set; }
    public string? Summary { get; set; }
    public string? Language { get; set; }
    public string? Source { get; set; }
    public string? Engine { get; set; }
    public IReadOnlyList<string> Sources { get; set; } = [];
    public IReadOnlyList<string> BasedOn { get; set; } = [];
    public IReadOnlyList<string> Tags { get; set; } = [];

    /// <summary>Mapa <c>extra</c> como texto YAML (solo el mapa, sin la clave); vacío si no hay.</summary>
    public string ExtraText { get; set; } = "";

    /// <summary>Forma original de <c>extra</c> en el núcleo. Mientras <see cref="ExtraText"/> no cambie se escribe tal
    /// cual, porque FM-022 pide conservar su contenido sin cambios.</summary>
    internal string? ExtraOriginal { get; set; }

    internal string? ExtraOriginalText { get; set; }

    /// <summary>Claves que el tipo elegido no admite y que tienen valor (UI-034): se señalan antes de guardar.</summary>
    public IReadOnlyList<string> UnsupportedKeys()
    {
        var keys = new List<string>();
        var type = Type;
        var knownType = type is null || Types.Contains(type);
        if (knownType && type is not (null or "source") && !string.IsNullOrEmpty(Source))
        {
            keys.Add("source");
        }
        if (knownType && type is not (null or "diagram") && !string.IsNullOrEmpty(Engine))
        {
            keys.Add("engine");
        }
        return keys;
    }

    /// <summary>Claves obligatorias del tipo (FM-013): las que el formulario muestra marcadas y con valor inicial.</summary>
    public static IReadOnlyList<string> RequiredKeys(string? type) => type switch
    {
        "source" => ["type", "title", "source"],
        "diagram" => ["type", "title", "engine"],
        _ => ["type", "title"]
    };

    /// <summary>Borrador para una página nueva: solo las claves obligatorias del tipo (UI-038).</summary>
    public static FrontmatterDraft ForNewPage(string type, string title) => new()
    {
        Type = type,
        Title = title,
        Source = type == "source" ? "" : null,
        Engine = type == "diagram" ? "mermaid" : null
    };

    internal FrontmatterDraft Clone() => new()
    {
        Type = Type, Title = Title, Summary = Summary, Language = Language, Source = Source, Engine = Engine,
        Sources = [.. Sources], BasedOn = [.. BasedOn], Tags = [.. Tags], ExtraText = ExtraText,
        ExtraOriginal = ExtraOriginal, ExtraOriginalText = ExtraOriginalText
    };

    internal PageFrontmatter ToFrontmatter()
    {
        string? Text(string? value, bool keepEmpty = false) => value is null || value.Length == 0 && !keepEmpty ? null : value;
        var type = Type is not null && Types.Contains(Type) ? Enum.Parse<PageType>(Type, ignoreCase: true) : (PageType?)null;
        return new PageFrontmatter(type, Text(Title), Text(Summary), Text(Language),
            // La clave obligatoria de una página de fuente se escribe aunque esté vacía: así el núcleo la valida y el
            // error sale en su línea en lugar de desaparecer.
            Text(Source, keepEmpty: Type == "source"), Text(Engine),
            Sources.Count == 0 ? null : Sources, BasedOn.Count == 0 ? null : BasedOn, Tags.Count == 0 ? null : Tags,
            ExtraYaml());
    }

    private string? ExtraYaml()
    {
        var text = ExtraText.Trim('\r', '\n');
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }
        if (ExtraOriginal is not null && ExtraText == ExtraOriginalText)
        {
            return ExtraOriginal;
        }
        return FrontmatterText.ExtraFromText(text);
    }
}

/// <summary>Resultado de leer el frontmatter del texto del editor.</summary>
/// <param name="Available">Si el bloque se pudo leer como YAML y el formulario puede editarlo. Si no, manda el texto.</param>
/// <param name="Draft">Valores leídos; vacío si no está disponible.</param>
/// <param name="Problem">Motivo (no localizado, para la prueba) si no está disponible: <c>missing</c> o <c>invalid</c>.</param>
public sealed record FrontmatterRead(bool Available, FrontmatterDraft Draft, string? Problem);

/// <summary>
/// Lectura y reescritura del bloque de frontmatter dentro del texto completo del editor (UI-032, UI-034). Se apoya en
/// el lector y el serializador canónico del núcleo (FM-022): el formulario nunca escribe YAML por su cuenta y el
/// cuerpo queda byte a byte como estaba.
/// </summary>
public static class FrontmatterText
{
    /// <summary>Lee el bloque de frontmatter del texto.</summary>
    public static FrontmatterRead Read(string markdown, string vault)
    {
        ArgumentNullException.ThrowIfNull(markdown);
        if (!TrySplit(markdown, out var yaml, out _))
        {
            return new(false, new FrontmatterDraft(), "missing");
        }
        var fields = PageYaml.Read(yaml.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n'),
            (_, _, _) => { }, out var complete);
        if (!complete)
        {
            return new(false, new FrontmatterDraft(), "invalid");
        }

        var draft = new FrontmatterDraft
        {
            Type = Scalar(fields, "type"),
            Title = Scalar(fields, "title"),
            Summary = Scalar(fields, "summary"),
            Language = Scalar(fields, "lang"),
            Source = Scalar(fields, "source"),
            Engine = Scalar(fields, "engine"),
            Sources = List(fields, "sources"),
            BasedOn = List(fields, "based_on"),
            Tags = List(fields, "tags")
        };
        if (fields.TryGetValue("extra", out var extra) && extra.Events[0] is MappingStart && extra.Extra is { } raw)
        {
            draft.ExtraOriginal = raw;
            draft.ExtraText = draft.ExtraOriginalText = ExtraToText(raw);
        }
        return new(true, draft, null);
    }

    /// <summary>
    /// Devuelve el texto con el bloque de frontmatter reescrito de forma canónica (FM-022) a partir del formulario. Lo
    /// que sigue al bloque no se toca; si el texto no tenía frontmatter, se antepone.
    /// </summary>
    public static string Apply(string markdown, FrontmatterDraft draft)
    {
        ArgumentNullException.ThrowIfNull(markdown);
        ArgumentNullException.ThrowIfNull(draft);
        var block = PageDocument.Utf8.GetString(new PageDocument(draft.ToFrontmatter(), "", [], []).Serialize());
        return TrySplit(markdown, out _, out var bodyIndex) ? block + markdown[bodyIndex..] : block + markdown;
    }

    /// <summary>Texto de una página nueva: solo el bloque con las claves obligatorias del tipo.</summary>
    public static string NewPage(string type, string title) => Apply("", FrontmatterDraft.ForNewPage(type, title));

    /// <summary>Índice del primer carácter después del bloque de frontmatter, o <c>-1</c> si no hay bloque cerrado.</summary>
    public static int BodyStart(string markdown) => TrySplit(markdown, out _, out var index) ? index : -1;

    /// <summary>Líneas (desde 1) de las claves de primer nivel del bloque de frontmatter, por nombre; vacío si no hay
    /// bloque. Sirve para colocar los errores de cada campo en su línea (UI-037).</summary>
    public static IReadOnlyDictionary<string, int> KeyLines(string markdown)
    {
        var result = new Dictionary<string, int>(StringComparer.Ordinal);
        if (!TrySplit(markdown, out _, out var bodyIndex))
        {
            return result;
        }
        var line = 1;
        var position = 0;
        var offset = markdown.StartsWith('﻿') ? 1 : 0;
        position = offset;
        while (position < bodyIndex)
        {
            var end = markdown.IndexOf('\n', position);
            end = end < 0 ? markdown.Length : end;
            var text = markdown.AsSpan(position, end - position).TrimEnd('\r');
            if (line > 1 && text.Length > 0 && text[0] is not (' ' or '\t' or '#' or '-'))
            {
                var colon = text.IndexOf(':');
                if (colon > 0)
                {
                    result.TryAdd(text[..colon].Trim().ToString(), line);
                }
            }
            position = end + 1;
            line++;
        }
        return result;
    }

    internal static string ExtraFromText(string text)
    {
        var trimmed = text.Trim();
        if (trimmed.StartsWith('{'))
        {
            return " " + trimmed;
        }
        return "\n" + string.Join('\n', trimmed.Split('\n').Select(line => "  " + line.TrimEnd('\r')));
    }

    private static string ExtraToText(string raw)
    {
        if (raw.StartsWith(' ') && raw.TrimStart().StartsWith('{'))
        {
            return raw.Trim();
        }
        var lines = raw.Replace("\r\n", "\n", StringComparison.Ordinal).Trim('\n').Split('\n');
        var indent = lines.Where(line => line.Trim().Length > 0).Select(line => line.Length - line.TrimStart(' ').Length)
            .DefaultIfEmpty(0).Min();
        return string.Join('\n', lines.Select(line => line.Length >= indent ? line[indent..] : line.TrimStart()));
    }

    private static string? Scalar(Dictionary<string, PageYaml.Field> fields, string key) =>
        fields.TryGetValue(key, out var field) && field.Events[0] is Scalar scalar && PageYaml.IsString(scalar)
            ? scalar.Value : null;

    private static string[] List(Dictionary<string, PageYaml.Field> fields, string key)
    {
        if (!fields.TryGetValue(key, out var field) || field.Events[0] is not SequenceStart)
        {
            return [];
        }
        var values = new List<string>();
        for (var index = 1; field.Events[index] is not SequenceEnd; index = PageYaml.NodeEnd(field.Events, index))
        {
            if (field.Events[index] is Scalar scalar && PageYaml.IsString(scalar) && !values.Contains(scalar.Value))
            {
                values.Add(scalar.Value);
            }
        }
        return [.. values];
    }

    /// <summary>Separa el bloque de frontmatter del resto con las mismas reglas del núcleo, pero sobre el texto tal
    /// cual (sin normalizar saltos de línea) para que el cuerpo no cambie ni un byte.</summary>
    private static bool TrySplit(string text, out string yaml, out int bodyIndex)
    {
        yaml = "";
        bodyIndex = 0;
        var start = text.StartsWith('﻿') ? 1 : 0;
        var first = text.IndexOf('\n', start);
        if (first < 0 || !text.AsSpan(start, first - start).TrimEnd('\r').SequenceEqual("---"))
        {
            return false;
        }
        var position = first + 1;
        while (position < text.Length)
        {
            var end = text.IndexOf('\n', position);
            var stop = end < 0 ? text.Length : end;
            if (text.AsSpan(position, stop - position).TrimEnd('\r').SequenceEqual("---"))
            {
                yaml = text[(first + 1)..position];
                bodyIndex = end < 0 ? text.Length : end + 1;
                return true;
            }
            position = stop + 1;
        }
        return false;
    }
}
