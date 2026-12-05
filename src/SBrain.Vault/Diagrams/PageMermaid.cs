using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace SBrain.Vault;

internal static class PageMermaid
{
    internal static IReadOnlyList<MermaidBlock> Check(PageDocument page, string path, string? slug,
        IMermaidValidator? validator, List<PageDiagnostic> diagnostics, bool writing)
    {
        var markdown = Markdown.Parse(page.Body);
        var fenced = markdown.Descendants<FencedCodeBlock>().Where(block => block.Info == "mermaid").ToArray();
        var isDiagram = page.Frontmatter.Type == PageType.Diagram;
        if (isDiagram && fenced.Length == 0)
        {
            diagnostics.Add(Diagnostic(path, "diagram-without-block", "Una página de diagrama requiere un bloque Mermaid."));
        }

        if (!isDiagram && fenced.Length == 0)
        {
            return [];
        }

        var prose = markdown.Descendants<ParagraphBlock>().Select(PlainText).FirstOrDefault(text => text.Length != 0);
        if (isDiagram && prose is null)
        {
            diagnostics.Add(Diagnostic(path, "diagram-without-description",
                "La página de diagrama no contiene un párrafo descriptivo.", severity: PageDiagnosticSeverity.Warning));
        }

        var blocks = new List<MermaidBlock>(fenced.Length);
        foreach (var block in fenced)
        {
            var line = page.BodyStartLine + block.Line;
            var column = block.Column + 1;
            var source = block.Lines.ToString();
            var validation = validator?.Validate(source)
                ?? new MermaidValidation(MermaidValidationStatus.Unavailable, "No se ha configurado el auxiliar Mermaid.");
            if (validation.Status != MermaidValidationStatus.Valid)
            {
                var code = validation.Status switch
                {
                    MermaidValidationStatus.Invalid => "mermaid-invalid",
                    MermaidValidationStatus.TooLarge => "mermaid-too-large",
                    MermaidValidationStatus.TimedOut => "mermaid-timeout",
                    MermaidValidationStatus.Unavailable => writing ? "validator-unavailable" : "check-failed",
                    _ => throw new InvalidOperationException("Estado de validación Mermaid desconocido.")
                };
                var severity = !writing && validation.Status == MermaidValidationStatus.Unavailable
                    ? PageDiagnosticSeverity.Warning : PageDiagnosticSeverity.Error;
                diagnostics.Add(Diagnostic(path, code, validation.Message ?? "No se pudo validar el bloque Mermaid.",
                    line, column, severity));
            }

            blocks.Add(new MermaidBlock(line, column, source, validation,
                Fallback(validation.AccessibleTitle, page.Frontmatter.Title ?? slug ?? path),
                Fallback(validation.AccessibleDescription, prose ?? page.Frontmatter.Summary ?? "Diagrama Mermaid.")));
        }

        return blocks.AsReadOnly();
    }

    private static string PlainText(ParagraphBlock paragraph) => string.Concat(paragraph.Inline?.Descendants<Inline>().Select(inline =>
        inline switch
        {
            LiteralInline literal => literal.Content.ToString(),
            CodeInline code => code.Content,
            HtmlEntityInline entity => entity.Transcoded.ToString(),
            AutolinkInline link => link.Url,
            LineBreakInline => " ",
            _ => string.Empty
        }) ?? []).Trim();

    private static string Fallback(string? preferred, string fallback) =>
        string.IsNullOrWhiteSpace(preferred) ? fallback : preferred;

    private static PageDiagnostic Diagnostic(string path, string code, string message, int? line = null,
        int? column = null, PageDiagnosticSeverity severity = PageDiagnosticSeverity.Error) =>
        new(path, "mermaid", "$.body", message, code) { Line = line, Column = column, Severity = severity };
}
