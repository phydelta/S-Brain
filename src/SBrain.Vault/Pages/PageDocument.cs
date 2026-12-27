using System.Text;
using YamlDotNet.Core.Events;

namespace SBrain.Vault;

internal sealed record PageDocument(
    PageFrontmatter Frontmatter,
    string Body,
    IReadOnlyList<PageReference> References,
    IReadOnlyList<PageDiagnostic> Diagnostics)
{
    internal static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    internal int BodyStartLine { get; init; } = 1;

    internal static PageDocument Parse(string path, string markdown, string currentVault)
    {
        var diagnostics = new List<PageDiagnostic>();
        var references = new List<PageReference>();
        var body = markdown;
        var fields = new Dictionary<string, PageYaml.Field>(StringComparer.Ordinal);
        var complete = false;

        var normalized = markdown.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        if (normalized.StartsWith('\uFEFF'))
        {
            normalized = normalized[1..];
        }

        if (TrySplitMarkdown(normalized, out var yaml, out var content, out var bodyStartLine))
        {
            body = content;
            fields = PageYaml.Read(yaml, (field, reason, code) => AddError(field, reason, code), out complete);
        }
        else
        {
            AddError("$", "La primera línea debe abrir el frontmatter con '---' y otra línea '---' debe cerrarlo.",
                "missing_frontmatter");
        }

        var type = GetText("type", required: true) switch
        {
            "entity" => PageType.Entity,
            "concept" => PageType.Concept,
            "source" => PageType.Source,
            "synthesis" => PageType.Synthesis,
            "diagram" => PageType.Diagram,
            var invalid => InvalidType(invalid)
        };
        var title = GetSingleLine("title", required: true);
        var summary = GetSingleLine("summary");
        var language = GetText("lang");
        if (language is not (null or "es" or "en"))
        {
            AddError("lang", "El idioma de la página debe ser 'es' o 'en'.", "unsupported_language");
            language = null;
        }

        var source = type == PageType.Source ? GetText("source", required: true) : null;
        if (source is not null && !CheckReference(source, "source", "$.source", fields["source"].Events[0].Start))
        {
            source = null;
        }

        var engine = type == PageType.Diagram ? GetText("engine", required: true) : null;
        if (engine is not (null or "mermaid"))
        {
            AddError("engine", "El motor de diagrama debe ser 'mermaid'.", "invalid_enum");
            engine = null;
        }

        var sources = GetList("sources");
        var basedOn = GetList("based_on");
        var tags = GetList("tags");
        string? extra = null;
        if (fields.TryGetValue("extra", out var extraField))
        {
            if (extraField.Events[0] is not MappingStart)
            {
                AddError("extra", "extra debe ser un mapa YAML.", "invalid_type");
            }
            else
            {
                extra = extraField.Extra;
            }
        }

        foreach (var field in fields.Keys)
        {
            var allowed = field switch
            {
                "type" or "title" or "summary" or "lang" or "sources" or "based_on" or "tags" or "extra" => true,
                "source" => type is null or PageType.Source,
                "engine" => type is null or PageType.Diagram,
                _ => false
            };

            if (!allowed)
            {
                AddError(field, $"La clave '{field}' no pertenece al esquema de la página.", "unknown_field");
            }
        }

        return new PageDocument(
            new PageFrontmatter(type, title, summary, language, source, engine, sources, basedOn, tags, extra),
            body, references, diagnostics) { BodyStartLine = bodyStartLine };

        void AddError(string field, string reason, string code, string? fieldPath = null) =>
            diagnostics.Add(new PageDiagnostic(path, field, fieldPath ?? (field == "$" ? "$" : "$." + field), reason, code));

        PageType? InvalidType(string? value)
        {
            if (value is not null)
            {
                AddError("type", "El tipo debe ser 'entity', 'concept', 'source', 'synthesis' o 'diagram'.", "invalid_enum");
            }

            return null;
        }

        string? GetText(string field, bool required = false)
        {
            if (!fields.TryGetValue(field, out var entry))
            {
                if (required && complete)
                {
                    AddError(field, $"La clave '{field}' es obligatoria.", "required");
                }

                return null;
            }

            if (entry.Events[0] is not Scalar value || !PageYaml.IsString(value))
            {
                AddError(field, $"'{field}' debe ser un texto YAML.", "invalid_type");
                return null;
            }

            return value.Value;
        }

        string? GetSingleLine(string field, bool required = false)
        {
            var value = GetText(field, required);
            if (value is null)
            {
                return null;
            }

            if (value.AsSpan().IndexOfAny("\r\n\u0085\u2028\u2029") >= 0 ||
                value.EnumerateRunes().Count() is < 1 or > 200)
            {
                AddError(field, $"'{field}' debe tener de 1 a 200 caracteres en una sola línea.", "invalid_length");
                return null;
            }

            return value;
        }

        IReadOnlyList<string>? GetList(string field)
        {
            if (!fields.TryGetValue(field, out var entry))
            {
                return null;
            }

            var events = entry.Events;
            if (events[0] is not SequenceStart)
            {
                AddError(field, $"'{field}' debe ser una lista YAML de textos.", "invalid_type");
                return null;
            }

            var values = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var position = 0;
            for (var i = 1; events[i] is not SequenceEnd; i = PageYaml.NodeEnd(events, i))
            {
                var location = FormattableString.Invariant($"$.{field}[{position++}]");
                if (events[i] is not Scalar item || !PageYaml.IsString(item))
                {
                    AddError(field, $"Cada elemento de '{field}' debe ser un texto YAML.", "invalid_type", location);
                    continue;
                }

                if (!seen.Add(item.Value))
                {
                    AddError(field, $"El valor '{item.Value}' está repetido en '{field}'.", "duplicate_item", location);
                }

                if (field == "tags")
                {
                    if (!PageNames.IsValid(item.Value, 50))
                    {
                        AddError(field, "La etiqueta debe usar de 1 a 50 minúsculas ASCII, dígitos y guiones simples.",
                            "invalid_format", location);
                        continue;
                    }
                }
                else if (!CheckReference(item.Value, field, location, item.Start))
                {
                    continue;
                }

                values.Add(item.Value);
            }

            return values.AsReadOnly();
        }

        bool CheckReference(string value, string field, string location, YamlDotNet.Core.Mark start)
        {
            if (!PageNames.TrySplitReference(value, currentVault, out var vault, out var slug))
            {
                AddError(field, "La referencia debe ser un slug válido, con un prefijo de vault opcional.",
                    "invalid_reference", location);
                return false;
            }

            references.Add(new PageReference(field, location, value, vault, slug,
                new ReferencePosition((int)start.Line + 1, (int)start.Column, location)));
            return true;
        }
    }

    private Markdig.Syntax.MarkdownDocument? _referenceBody;
    internal Markdig.Syntax.MarkdownDocument ReferenceBody => _referenceBody ??= ReferenceMarkdown.Parse(Body);

    /// <summary>Secciones de la página a las que se puede enlazar (LNK-007), en su orden.</summary>
    internal IEnumerable<string> LinkableSections() => ReferenceMarkdown.LinkableSections(ReferenceBody, Body);

    internal byte[] Serialize()
    {
        var text = new StringBuilder("---\n");
        WriteText("type", Frontmatter.Type?.ToString().ToLowerInvariant());
        WriteText("title", Frontmatter.Title);
        WriteText("summary", Frontmatter.Summary);
        WriteText("lang", Frontmatter.Language);
        WriteText("source", Frontmatter.Source);
        WriteText("engine", Frontmatter.Engine);
        WriteList("sources", Frontmatter.Sources);
        WriteList("based_on", Frontmatter.BasedOn);
        WriteList("tags", Frontmatter.Tags);
        if (Frontmatter.ExtraYaml is { } extra)
        {
            text.Append("extra:").Append(extra);
            if (text[^1] != '\n')
            {
                text.Append('\n');
            }
        }

        text.Append("---\n").Append(Body);
        return Utf8.GetBytes(text.ToString());

        void WriteText(string field, string? value)
        {
            if (value is not null)
            {
                text.Append(field).Append(": ");
                PageYaml.AppendString(text, value);
                text.Append('\n');
            }
        }

        void WriteList(string field, IReadOnlyList<string>? values)
        {
            if (values is null)
            {
                return;
            }

            text.Append(field).Append(": [");
            for (var i = 0; i < values.Count; i++)
            {
                if (i > 0)
                {
                    text.Append(", ");
                }

                PageYaml.AppendString(text, values[i], flow: true);
            }

            text.Append("]\n");
        }
    }

    private static bool TrySplitMarkdown(string markdown, out string yaml, out string body, out int bodyStartLine)
    {
        yaml = string.Empty;
        body = markdown;
        bodyStartLine = 1;
        if (!markdown.StartsWith("---\n", StringComparison.Ordinal))
        {
            return false;
        }

        var start = 4;
        var line = 2;
        while (start < markdown.Length)
        {
            var newline = markdown.IndexOf('\n', start);
            var end = newline < 0 ? markdown.Length : newline;
            if (markdown.AsSpan(start, end - start).SequenceEqual("---"))
            {
                yaml = markdown[4..start];
                body = newline < 0 ? string.Empty : markdown[(newline + 1)..];
                bodyStartLine = line + 1;
                return true;
            }

            start = end + 1;
            line++;
        }

        return false;
    }
}

internal sealed record PageReference(string Field, string FieldPath, string Value, string Vault, string Slug,
    ReferencePosition Position);
