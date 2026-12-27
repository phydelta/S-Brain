using Markdig;
using Markdig.Helpers;
using Markdig.Parsers;
using Markdig.Parsers.Inlines;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace SBrain.Vault;

internal static class ReferenceMarkdown
{
    private static readonly MarkdownPipeline Pipeline = CreatePipeline();
    private const string LineBreaks = "\r\n\u0085\u2028\u2029";

    internal static MarkdownDocument Parse(string body) => Markdown.Parse(body, Pipeline);

    internal static IEnumerable<ReferenceToken> References(MarkdownDocument document) =>
        document.Descendants<ReferenceInline>().SelectMany(inline => inline.Tokens);

    internal static ReferencePosition? FindHeading(MarkdownDocument document, string body, string section, int bodyStartLine)
    {
        foreach (var heading in document.Descendants<HeadingBlock>())
        {
            if (HeadingText(heading, body) == section)
            {
                var first = heading.Inline!.FirstChild!;
                if (!heading.IsSetext)
                {
                    return new ReferencePosition(heading.Line + bodyStartLine, heading.Column + 1);
                }

                var lineStarts = document.LineStartIndexes!;
                var row = lineStarts.BinarySearch(first.Span.Start);
                row = row < 0 ? ~row - 1 : row;
                return new ReferencePosition(row + bodyStartLine, first.Span.Start - lineStarts[row] + 1);
            }
        }

        return null;
    }

    /// <summary>Secciones a las que se puede enlazar (LNK-007), en el orden del documento: los encabezados cuyo texto
    /// cabe en la gramática de un wikilink.</summary>
    internal static IEnumerable<string> LinkableSections(MarkdownDocument document, string body) =>
        document.Descendants<HeadingBlock>().Select(heading => HeadingText(heading, body)).OfType<string>()
            .Where(text => IsSection(text) && text.IndexOfAny(['|', ']', '\r', '\n']) < 0);

    /// <summary>Texto Markdown de un encabezado, con el que se comparan las secciones.</summary>
    private static string? HeadingText(HeadingBlock heading, string body) =>
        heading.Inline?.FirstChild is { } first && heading.Inline.LastChild is { } last
            ? body.AsSpan(first.Span.Start, last.Span.End - first.Span.Start + 1).Trim().ToString() : null;

    private static bool IsSection(string section) =>
        section.Length > 0 && section[0] != '^' && !section.Contains('\\');

    /// <summary>Si la ruta, relativa a <c>raw/assets/</c>, puede ser el destino de un embed (LNK-004).</summary>
    internal static bool IsImageTarget(string target)
    {
        var extension = target.LastIndexOf('.');
        return extension >= 0 && target[extension..] is (".png" or ".jpg" or ".jpeg" or ".gif" or ".webp" or ".svg") &&
            target[..extension].Split('/').All(part => PageNames.IsValid(part));
    }

    /// <summary>Canal con la gramática de referencias de §6.4. La web lo reutiliza con sus extensiones
    /// (<paramref name="configure"/>) para reconocer wikilinks y citas igual que al validar.</summary>
    internal static MarkdownPipeline CreatePipeline(Action<MarkdownPipelineBuilder>? configure = null)
    {
        var builder = new MarkdownPipelineBuilder().UsePreciseSourceLocation();
        configure?.Invoke(builder);
        builder.InlineParsers.InsertBefore<LinkInlineParser>(new ReferenceParser());
        return builder.Build();
    }

    internal sealed class ReferenceInline(List<ReferenceToken> tokens) : LeafInline
    {
        internal IReadOnlyList<ReferenceToken> Tokens { get; } = tokens;
    }

    private sealed class ReferenceParser : InlineParser
    {
        internal ReferenceParser() => OpeningCharacters = ['[', '!'];

        public override bool Match(InlineProcessor processor, ref StringSlice slice)
        {
            var span = slice.AsSpan();
            var embed = span.StartsWith("![[");
            var citation = span.StartsWith("[@");
            if (!embed && !citation && !span.StartsWith("[["))
            {
                return false;
            }

            var lineEnd = span.IndexOfAny(LineBreaks);
            var line = lineEnd < 0 ? span : span[..lineEnd];
            var start = slice.Start;
            if (citation)
            {
                var end = line.IndexOf(']');
                if (end < 0 || IsMarkdownLink(processor, slice, end) ||
                    ParseCitation(processor, start, line[1..end]) is not { } items)
                {
                    return false;
                }

                return Finish(processor, ref slice, end + 1, items);
            }

            var openingLength = embed ? 3 : 2;
            var contents = line[openingLength..];
            var closingBracket = contents.IndexOf(']');
            var kind = embed ? ReferenceKind.Embed : ReferenceKind.Wikilink;
            processor.GetSourcePosition(start, out var row, out var column);
            if (closingBracket >= 0 && contents[closingBracket..].StartsWith("]]") &&
                ParseLink(contents[..closingBracket], kind, row, column) is { } token)
            {
                return Finish(processor, ref slice, openingLength + closingBracket + 2, [token]);
            }

            // Consume only the opener on failure so a later valid reference on the line still resolves.
            return Finish(processor, ref slice, openingLength,
                [new ReferenceToken(kind, row, column, null,
                    line[..openingLength].ToString())]);
        }

        private static bool IsMarkdownLink(InlineProcessor processor, StringSlice slice, int end)
        {
            var first = slice;
            slice.Start += end + 1;
            if (slice.CurrentChar == '(' && LinkHelper.TryParseInlineLink(ref slice, out _, out _, out _, out _))
            {
                return true;
            }

            if (slice.CurrentChar == '[' && slice.PeekChar() != ']')
            {
                return LinkHelper.TryParseLabel(ref slice, out var alternate, out _) &&
                    processor.Document.ContainsLinkReferenceDefinition(alternate!);
            }

            return LinkHelper.TryParseLabel(ref first, out var label, out _) &&
                processor.Document.ContainsLinkReferenceDefinition(label!);
        }

        private static bool Finish(InlineProcessor processor, ref StringSlice slice, int length, List<ReferenceToken> tokens)
        {
            var start = processor.GetSourcePosition(slice.Start);
            slice.Start += length;
            processor.Inline = new ReferenceInline(tokens)
            {
                Span = new SourceSpan(start, processor.GetSourcePosition(slice.Start - 1))
            };
            return true;
        }

        private static List<ReferenceToken>? ParseCitation(InlineProcessor processor, int start, ReadOnlySpan<char> text)
        {
            var tokens = new List<ReferenceToken>();
            var offset = 1;
            while (true)
            {
                var separator = text.IndexOf(';');
                var item = separator < 0 ? text : text[..separator];
                if (item.IsEmpty || item[0] != '@')
                {
                    return null;
                }

                var comma = item.IndexOf(',');
                var key = (comma < 0 ? item[1..] : item[1..comma]).ToString();
                if (!PageNames.TrySplitReference(key, "", out var vault, out var target) || comma == item.Length - 1)
                {
                    return null;
                }

                processor.GetSourcePosition(start + offset, out var line, out var column);
                tokens.Add(new ReferenceToken(ReferenceKind.Citation, line, column, vault, target,
                    Locator: comma < 0 ? null : item[(comma + 1)..].ToString()));
                if (separator < 0)
                {
                    return tokens;
                }

                var rest = text[(separator + 1)..];
                text = rest.TrimStart(' ');
                offset += separator + 1 + rest.Length - text.Length;
            }
        }

        private static ReferenceToken? ParseLink(ReadOnlySpan<char> contents, ReferenceKind kind, int line, int column)
        {
            string? label = null;
            var pipe = contents.IndexOf('|');
            if (pipe >= 0)
            {
                label = contents[(pipe + 1)..].ToString();
                if (label.Length == 0)
                {
                    return null;
                }

                contents = contents[..(pipe > 0 && contents[pipe - 1] == '\\' ? pipe - 1 : pipe)];
            }

            if (kind == ReferenceKind.Embed)
            {
                var colon = contents.IndexOf(':');
                var vault = colon < 0 ? "" : contents[..colon].ToString();
                var target = contents[(colon + 1)..].ToString();
                if ((colon >= 0 && !PageNames.IsValid(vault, 64)) || !IsImageTarget(target))
                {
                    return null;
                }

                return new ReferenceToken(kind, line, column, vault, target, Label: label);
            }

            var hash = contents.IndexOf('#');
            var section = hash < 0 ? null : contents[(hash + 1)..].ToString();
            if (section is not null && !IsSection(section))
            {
                return null;
            }

            var reference = (hash < 0 ? contents : contents[..hash]).ToString();
            return PageNames.TrySplitReference(reference, "", out var targetVault, out var slug)
                ? new ReferenceToken(kind, line, column, targetVault, slug, section, label)
                : null;
        }
    }
}

internal sealed record ReferenceToken(ReferenceKind Kind, int Line, int Column, string? Vault,
    string Target, string? Section = null, string? Label = null, string? Locator = null);
