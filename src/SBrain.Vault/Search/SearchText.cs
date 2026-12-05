using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using Snowball;

namespace SBrain.Vault;

internal static partial class SearchText
{
    internal const int AnalyzerVersion = 1;

    internal static (string Exact, string Roots) Analyze(string text, string language, Stemmer stemmer)
    {
        var exact = new StringBuilder();
        var roots = new StringBuilder();
        foreach (Match word in Words().Matches(text))
        {
            var normalized = Normalize(word.Value);
            exact.Append(normalized).Append(' ');
            roots.Append(language).Append('x').Append(stemmer.Stem(normalized)).Append(' ');
        }
        return (exact.ToString(), roots.ToString());
    }

    internal static Stemmer StemmerFor(string language) => language == "es"
        ? new SpanishStemmer()
        : new EnglishStemmer();

    internal static string Normalize(string text) => string.Concat(text.ToLowerInvariant().Normalize(NormalizationForm.FormD)
        .EnumerateRunes().Where(rune => Rune.GetUnicodeCategory(rune) is not
            (UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark)));

    internal static SearchExpression? Query(string query)
    {
        const string textFields = "{title summary tags headings body diagrams}";
        const string rootsFields = "{r_title r_summary r_tags r_headings r_body r_diagrams}";
        var exact = new HashSet<string>(StringComparer.Ordinal);
        var roots = new HashSet<string>(StringComparer.Ordinal);
        var terms = new List<string[]>();
        var es = StemmerFor("es");
        var en = StemmerFor("en");
        foreach (Match part in QueryParts().Matches(query))
        {
            var words = Words().Matches(part.Value).Select(word => Normalize(word.Value)).ToArray();
            if (part.Value.StartsWith('"'))
            {
                Add(words);
            }
            else
            {
                foreach (var word in words)
                {
                    Add([word]);
                }
            }
        }

        return exact.Count == 0 ? null : new(string.Join(" OR ", exact), string.Join(" OR ", exact.Concat(roots)), terms);

        void Add(string[] words)
        {
            if (words.Length == 0)
            {
                return;
            }

            if (exact.Add($"{textFields}:\"{string.Join(' ', words)}\""))
            {
                terms.Add(words);
            }
            roots.Add($"{rootsFields}:\"{string.Join(' ', words.Select(word => "esx" + es.Stem(word)))}\"");
            roots.Add($"{rootsFields}:\"{string.Join(' ', words.Select(word => "enx" + en.Stem(word)))}\"");
        }
    }

    internal static (string Body, string Headings, string Diagrams) Extract(MarkdownDocument document, bool allInBody = false)
    {
        var body = new StringBuilder();
        var headings = new StringBuilder();
        var diagrams = new StringBuilder();
        foreach (var leaf in document.Descendants<LeafBlock>())
        {
            switch (leaf)
            {
                case FencedCodeBlock { Info: "mermaid" } mermaid when !allInBody:
                    diagrams.AppendLine(mermaid.Lines.ToString());
                    break;
                case CodeBlock code:
                    body.AppendLine(code.Lines.ToString());
                    break;
                case HeadingBlock heading when !allInBody:
                    AppendInline(headings, heading.Inline);
                    break;
                default:
                    AppendInline(body, leaf.Inline);
                    break;
            }
        }
        return (body.ToString(), headings.ToString(), diagrams.ToString());
    }

    internal static string Snippet(string[] fields, SearchExpression query, string language)
    {
        // Los campos se guardan por peso decreciente; el título y las etiquetas solo aportan contexto.
        var best = (Text: "", Start: 0, Matches: 0);
        var stemmer = StemmerFor(language);
        var exact = query.Terms.ToLookup(term => term[0], StringComparer.Ordinal);
        var roots = query.Terms.Select(term => term.Select(stemmer.Stem).ToArray())
            .ToLookup(term => term[0], StringComparer.Ordinal);
        foreach (var field in fields)
        {
            var plain = Whitespace().Replace(field, " ").Trim();
            var firstExact = -1;
            var firstRoot = -1;
            foreach (Match word in Words().Matches(plain))
            {
                var normalized = Normalize(word.Value);
                if (exact[normalized].Any(term => Matches(word, term, null)))
                {
                    firstExact = word.Index;
                    break;
                }
                if (firstRoot == -1 && roots[stemmer.Stem(normalized)].Any(term => Matches(word, term, stemmer)))
                {
                    firstRoot = word.Index;
                }
            }
            if (firstExact >= 0)
            {
                best = (plain, firstExact, 2);
                break;
            }
            if (firstRoot >= 0 && best.Matches == 0)
            {
                best = (plain, firstRoot, 1);
            }
        }
        if (best.Matches == 0)
        {
            var fallback = fields[0].Length > 0 ? fields[0] : fields[2].Length > 0 ? fields[2] : fields[1];
            best.Text = Whitespace().Replace(fallback, " ").Trim();
        }
        var start = Math.Max(0, best.Start - 65);
        if (start > 0 && best.Text.IndexOf(' ', start, best.Start - start) is var next && next >= 0)
        {
            start = next + 1;
        }
        if (start > 0 && char.IsLowSurrogate(best.Text[start]))
        {
            start--;
        }
        var slice = best.Text.AsSpan(start);
        var length = Math.Min(240, slice.Length);
        if (length > 0 && char.IsHighSurrogate(slice[length - 1]))
        {
            length--;
        }
        return slice[..length].TrimEnd().ToString();
    }

    private static bool Matches(Match first, string[] terms, Stemmer? stemmer)
    {
        var word = first;
        for (var i = 1; i < terms.Length; i++)
        {
            word = word.NextMatch();
            if (!word.Success)
            {
                return false;
            }
            var normalized = Normalize(word.Value);
            if ((stemmer?.Stem(normalized) ?? normalized) != terms[i])
            {
                return false;
            }
        }
        return true;
    }

    private static void AppendInline(StringBuilder output, ContainerInline? inlines)
    {
        if (inlines is null)
        {
            return;
        }
        foreach (var inline in inlines.Descendants<Inline>())
        {
            switch (inline)
            {
                case LiteralInline literal: output.Append(literal.Content); break;
                case CodeInline code: output.Append(code.Content); break;
                case HtmlEntityInline entity: output.Append(entity.Transcoded); break;
                case AutolinkInline link: output.Append(link.Url); break;
                case LineBreakInline: output.Append(' '); break;
                case ReferenceMarkdown.ReferenceInline reference:
                    foreach (var token in reference.Tokens.Where(token => token.Vault is not null))
                    {
                        output.Append(token.Label ?? token.Target);
                        if (token.Label is not null && token.Label != token.Target)
                        {
                            output.Append(' ').Append(token.Target);
                        }
                    }
                    break;
            }
        }
        output.AppendLine();
    }

    [GeneratedRegex(@"[\p{L}\p{N}\p{Co}][\p{L}\p{N}\p{Co}\p{M}]*", RegexOptions.CultureInvariant)]
    private static partial Regex Words();

    [GeneratedRegex("\"[^\"]*(?:\"|$)|[^\\s\"]+", RegexOptions.CultureInvariant)]
    private static partial Regex QueryParts();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex Whitespace();
}

internal sealed record SearchExpression(string Exact, string All, IReadOnlyList<string[]> Terms);
