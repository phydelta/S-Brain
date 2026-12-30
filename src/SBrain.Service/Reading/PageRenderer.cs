using System.Globalization;
using System.Text;
using Markdig;
using Markdig.Extensions.AutoIdentifiers;
using Markdig.Extensions.EmphasisExtras;
using Markdig.Helpers;
using Markdig.Renderers;
using Markdig.Renderers.Html;
using Markdig.Renderers.Html.Inlines;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using SBrain.Vault;

namespace SBrain.Service;

/// <summary>Trozo del cuerpo de una página, en el orden del documento.</summary>
public abstract record PageSegment;

/// <summary>HTML ya saneado: lo genera siempre <see cref="PageRenderer"/> desde el árbol de Markdown, con el texto
/// escapado, así que se puede pintar tal cual.</summary>
public sealed record HtmlSegment(string Html) : PageSegment;

/// <summary>Bloque Mermaid de primer nivel. Solo lleva su código fuente (datos, no marcado): el diagrama lo dibuja el
/// entorno aislado de §6.6.</summary>
public sealed record DiagramSegment(MermaidBlock Block) : PageSegment;

/// <summary>Encabezado del cuerpo con el <c>id</c> de su ancla (para el índice de la página).</summary>
public sealed record PageHeading(string Id, string Text, int Level);

public sealed record RenderedPage(IReadOnlyList<PageSegment> Segments, IReadOnlyList<PageHeading> Headings);

/// <summary>Título, resumen y tipo de la página de destino de una referencia.</summary>
internal sealed record PageSummary(string Title, string? Summary, PageType? Type = null);

/// <summary>Lo que el render necesita saber de fuera de la página: el estado ya calculado de sus referencias (lo
/// resuelve el núcleo, no la web), los títulos de destino y el texto localizado.</summary>
internal sealed class PageRenderContext
{
    /// <summary>Referencias de la página según el grafo del núcleo (<see cref="ReferenceGraph"/>).</summary>
    public IReadOnlyList<VaultReference> References { get; init; } = [];

    /// <summary>Título y resumen de una página (vault, slug), o <c>null</c> si no se conoce.</summary>
    public Func<string, string, PageSummary?> FindPage { get; init; } = (_, _) => null;

    /// <summary>Vaults que existen pero no están disponibles (REPO-013): una referencia a ellos no está rota.</summary>
    public IReadOnlySet<string> UnavailableVaults { get; init; } = new HashSet<string>();

    /// <summary>Textos localizados por clave (<c>Reading_*</c> de <c>ReadingTexts</c>).</summary>
    public Func<string, string> Text { get; init; } = key => key;
}

/// <summary>
/// Convierte el cuerpo de una página en segmentos en el orden del documento (UI-015, UI-017 a UI-019, SEC-036).
/// </summary>
/// <remarks>
/// Seguridad: el HTML del contenido se desactiva (<c>DisableHtml</c>), de modo que lo escrito como HTML sale como
/// texto escapado; los enlaces de Markdown solo admiten <c>http</c>, <c>https</c>, <c>mailto</c> y rutas internas;
/// las imágenes de Markdown no cargan nada (sale su texto alternativo). Los diagramas no se sacan troceando el HTML ya
/// generado, sino repartiendo los <i>bloques</i> del árbol: cada segmento HTML se genera solo con los bloques que lo
/// forman, así que ningún trozo de HTML se vuelve a interpretar como marcado. Un bloque Mermaid anidado en una lista o
/// una cita no es de primer nivel y se muestra como bloque de código con su fuente.
/// </remarks>
internal static class PageRenderer
{
    /// <summary>Prefijo de los <c>id</c> de los encabezados, para que no choquen con los de la propia web
    /// (<c>contenido</c>…).</summary>
    internal const string HeadingIdPrefix = "sec-";

    internal static readonly MarkdownPipeline Pipeline = ReferenceMarkdown.CreatePipeline(builder => builder
        .DisableHtml()
        .UsePipeTables()
        .UseTaskLists()
        .UseFootnotes()
        .UseAutoLinks()
        .UseEmphasisExtras(EmphasisExtraOptions.Strikethrough)
        .UseAutoIdentifiers(AutoIdentifierOptions.GitHub));

    /// <summary>Ancla del encabezado con ese texto (la que usan los enlaces <c>[[slug#Sección]]</c>).</summary>
    internal static string SectionAnchor(string section) => HeadingIdPrefix + LinkHelper.UrilizeAsGfm(section);

    internal static RenderedPage Render(VaultPage page, PageRenderContext context)
    {
        var document = Markdown.Parse(page.Body, Pipeline);
        var headings = PrepareHeadings(document);
        ReplaceAlignmentStyles(document);
        var references = context.References
            .Where(reference => reference.Kind is ReferenceKind.Wikilink or ReferenceKind.Embed or ReferenceKind.Citation)
            .GroupBy(reference => (reference.Position.Line, reference.Position.Column))
            .ToDictionary(group => group.Key, group => group.First());
        var diagrams = page.MermaidBlocks.GroupBy(block => block.Line).ToDictionary(group => group.Key, group => group.First());

        var segments = new List<PageSegment>();
        var writer = new StringWriter(CultureInfo.InvariantCulture);
        var renderer = CreateRenderer(writer, page, context, references);
        foreach (var block in document)
        {
            if (block is FencedCodeBlock { Info: "mermaid" } fenced &&
                diagrams.GetValueOrDefault(page.BodyStartLine + fenced.Line) is { } diagram)
            {
                Flush();
                segments.Add(new DiagramSegment(diagram));
                continue;
            }
            renderer.Render(block);
        }
        Flush();
        return new(segments, headings);

        void Flush()
        {
            var html = writer.ToString();
            if (!string.IsNullOrWhiteSpace(html))
            {
                segments.Add(new HtmlSegment(html));
            }
            writer.GetStringBuilder().Clear();
        }
    }

    private static List<PageHeading> PrepareHeadings(MarkdownDocument document)
    {
        var headings = new List<PageHeading>();
        foreach (var heading in document.Descendants<HeadingBlock>())
        {
            var attributes = heading.GetAttributes();
            if (string.IsNullOrEmpty(attributes.Id))
            {
                continue;
            }
            attributes.Id = HeadingIdPrefix + attributes.Id;
            headings.Add(new(attributes.Id, PlainText(heading.Inline), heading.Level));
        }
        return headings;
    }

    /// <summary>Markdig marca la alineación de las columnas con <c>style</c>, atributo que SEC-036 no conserva: se
    /// quita la alineación de la definición de la columna y se pone la clase de Bootstrap en cada celda.</summary>
    private static void ReplaceAlignmentStyles(MarkdownDocument document)
    {
        foreach (var table in document.Descendants<Markdig.Extensions.Tables.Table>())
        {
            var columns = table.ColumnDefinitions;
            foreach (var cell in table.Descendants<Markdig.Extensions.Tables.TableCell>())
            {
                var alignment = cell.ColumnIndex >= 0 && cell.ColumnIndex < columns.Count
                    ? columns[cell.ColumnIndex].Alignment : null;
                var css = alignment switch
                {
                    Markdig.Extensions.Tables.TableColumnAlign.Left => "text-start",
                    Markdig.Extensions.Tables.TableColumnAlign.Center => "text-center",
                    Markdig.Extensions.Tables.TableColumnAlign.Right => "text-end",
                    _ => null
                };
                if (css is not null)
                {
                    cell.GetAttributes().AddClass(css);
                }
            }
            for (var index = 0; index < columns.Count; index++)
            {
                columns[index].Alignment = null;
            }
        }
    }

    private static string PlainText(ContainerInline? container)
    {
        var text = new StringBuilder();
        foreach (var inline in container?.Descendants<Inline>() ?? [])
        {
            switch (inline)
            {
                case LiteralInline literal:
                    text.Append(literal.Content.ToString());
                    break;
                case CodeInline code:
                    text.Append(code.Content);
                    break;
                case LineBreakInline:
                    text.Append(' ');
                    break;
                case ReferenceMarkdown.ReferenceInline reference:
                    text.Append(string.Join(' ', reference.Tokens.Select(token => token.Label ?? token.Target)));
                    break;
            }
        }
        return text.ToString().Trim();
    }

    private static HtmlRenderer CreateRenderer(TextWriter writer, VaultPage page, PageRenderContext context,
        IReadOnlyDictionary<(int Line, int Column), VaultReference> references)
    {
        var renderer = new HtmlRenderer(writer);
        Pipeline.Setup(renderer);
        renderer.ObjectRenderers.Replace<LinkInlineRenderer>(new SafeLinkRenderer());
        renderer.ObjectRenderers.Replace<AutolinkInlineRenderer>(new SafeAutolinkRenderer());
        renderer.ObjectRenderers.Replace<HeadingRenderer>(new AnchoredHeadingRenderer(context.Text("Reading_HeadingAnchor")));
        renderer.ObjectRenderers.Add(new ReferenceRenderer(page, context, references));
        return renderer;
    }

    // ----- Enlaces de Markdown (SEC-036) -----

    private enum LinkKind { Blocked, Internal, External }

    /// <summary>Solo se admiten <c>http</c>, <c>https</c>, <c>mailto</c> y rutas de la propia web. Se descartan los
    /// espacios y caracteres de control porque el navegador los ignora dentro del esquema (<c>java&#9;script:</c>).</summary>
    internal static bool IsAllowedUrl(string? url) => Classify(url) != LinkKind.Blocked;

    private static LinkKind Classify(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return LinkKind.Blocked;
        }
        var clean = new string(url.Where(character => !char.IsControl(character) && !char.IsWhiteSpace(character)).ToArray());
        if (clean.StartsWith("//", StringComparison.Ordinal) || clean.StartsWith('\\'))
        {
            return LinkKind.Blocked;
        }
        if (clean[0] is '#' or '/' or '?')
        {
            return LinkKind.Internal;
        }
        var colon = clean.IndexOf(':');
        var firstSeparator = clean.IndexOfAny(['/', '?', '#']);
        if (colon < 0 || firstSeparator >= 0 && firstSeparator < colon)
        {
            return LinkKind.Internal;
        }
        return clean[..colon].ToLowerInvariant() switch
        {
            "http" or "https" or "mailto" => LinkKind.External,
            _ => LinkKind.Blocked
        };
    }

    private static bool InsideLink(LinkInline link)
    {
        for (var parent = link.Parent; parent is not null; parent = (parent as Inline)?.Parent)
        {
            if (parent is LinkInline { IsImage: false })
            {
                return true;
            }
        }
        return false;
    }

    private sealed class SafeLinkRenderer : HtmlObjectRenderer<LinkInline>
    {
        protected override void Write(HtmlRenderer renderer, LinkInline link)
        {
            // Una imagen no carga nada (SEC-036, SEC-037): si es externa se muestra como un enlace con su texto
            // alternativo (salvo dentro de otro enlace, que no puede anidarse); si no, queda solo el texto alternativo.
            // Un enlace con esquema no admitido pierde el enlace y conserva el texto.
            var kind = Classify(link.Url);
            if (link.IsImage && (kind != LinkKind.External || InsideLink(link)))
            {
                kind = LinkKind.Blocked;
            }
            if (kind == LinkKind.Blocked)
            {
                renderer.WriteChildren(link);
                return;
            }
            renderer.Write("<a href=\"").WriteEscapeUrl(link.Url!).Write('"');
            if (!string.IsNullOrEmpty(link.Title))
            {
                renderer.Write(" title=\"").WriteEscape(link.Title).Write('"');
            }
            if (kind == LinkKind.External)
            {
                renderer.Write(" rel=\"noopener noreferrer nofollow\"");
            }
            renderer.Write('>');
            renderer.WriteChildren(link);
            renderer.Write("</a>");
        }
    }

    private sealed class SafeAutolinkRenderer : HtmlObjectRenderer<AutolinkInline>
    {
        protected override void Write(HtmlRenderer renderer, AutolinkInline link)
        {
            var url = link.IsEmail ? "mailto:" + link.Url : link.Url;
            var kind = Classify(url);
            if (kind == LinkKind.Blocked)
            {
                renderer.WriteEscape(link.Url);
                return;
            }
            renderer.Write("<a href=\"").WriteEscapeUrl(url).Write("\" rel=\"noopener noreferrer nofollow\">")
                .WriteEscape(link.Url).Write("</a>");
        }
    }

    private sealed class AnchoredHeadingRenderer(string anchorLabel) : HtmlObjectRenderer<HeadingBlock>
    {
        protected override void Write(HtmlRenderer renderer, HeadingBlock heading)
        {
            var tag = "h" + Math.Clamp(heading.Level, 1, 6).ToString(CultureInfo.InvariantCulture);
            renderer.Write('<').Write(tag);
            renderer.WriteAttributes(heading);
            renderer.Write('>');
            renderer.WriteLeafInline(heading);
            if (heading.TryGetAttributes()?.Id is { Length: > 0 } id)
            {
                renderer.Write(" <a class=\"heading-anchor\" href=\"#").WriteEscapeUrl(id).Write("\" aria-label=\"")
                    .WriteEscape(anchorLabel).Write("\">#</a>");
            }
            renderer.Write("</").Write(tag).WriteLine(">");
        }
    }

    // ----- Wikilinks y citas (UI-017 a UI-019) -----

    private sealed class ReferenceRenderer(VaultPage page, PageRenderContext context,
        IReadOnlyDictionary<(int Line, int Column), VaultReference> references)
        : HtmlObjectRenderer<ReferenceMarkdown.ReferenceInline>
    {
        protected override void Write(HtmlRenderer renderer, ReferenceMarkdown.ReferenceInline inline)
        {
            var tokens = inline.Tokens;
            if (tokens is [{ Kind: ReferenceKind.Citation }, ..])
            {
                renderer.Write("<span class=\"sb-cite\">[");
                for (var index = 0; index < tokens.Count; index++)
                {
                    if (index > 0)
                    {
                        renderer.Write("; ");
                    }
                    WriteToken(renderer, tokens[index]);
                }
                renderer.Write("]</span>");
                return;
            }
            foreach (var token in tokens)
            {
                WriteToken(renderer, token);
            }
        }

        private void WriteToken(HtmlRenderer renderer, ReferenceToken token)
        {
            // Una apertura que no llegó a ser referencia (gramática inválida) es texto.
            if (token.Vault is null)
            {
                renderer.WriteEscape(token.Target);
                return;
            }
            // La posición es la misma que usa el núcleo al validar (línea del Markdown completo y columna desde uno).
            if (!references.TryGetValue((token.Line + page.BodyStartLine, token.Column + 1), out var reference))
            {
                renderer.WriteEscape(token.Kind == ReferenceKind.Citation ? "@" + token.Target : token.Target);
                return;
            }
            switch (token.Kind)
            {
                case ReferenceKind.Wikilink:
                    WriteWikilink(renderer, token, reference);
                    break;
                case ReferenceKind.Citation:
                    WriteCitation(renderer, token, reference);
                    break;
                default:
                    WriteEmbed(renderer, token, reference);
                    break;
            }
        }

        private void WriteWikilink(HtmlRenderer renderer, ReferenceToken token, VaultReference reference)
        {
            var target = context.FindPage(reference.TargetVault, reference.Target);
            var label = !string.IsNullOrEmpty(token.Label) ? token.Label : target?.Title ?? reference.Target;
            var sameVault = reference.TargetVault == reference.From.Vault;
            if (reference.State is ReferenceState.Resolved or ReferenceState.MissingSection)
            {
                var broken = reference.State != ReferenceState.Resolved;
                var href = ShellRoutes.VaultPage(reference.TargetVault, reference.Target) +
                    (reference.Section is { Length: > 0 } section ? "#" + SectionAnchor(section) : "");
                OpenTarget(renderer, "a", broken ? "sb-link sb-broken" : "sb-link", href,
                    PreviewKey.Format("page", reference));
                renderer.WriteEscape(label);
                renderer.Write("</a>");
                WriteBrokenMark(renderer, broken);
            }
            else
            {
                var unavailable = context.UnavailableVaults.Contains(reference.TargetVault);
                // Un wikilink a una página que no existe ofrece crearla (UI-018); el resto no tiene destino.
                var create = reference.State == ReferenceState.MissingTarget && !unavailable &&
                    !context.UnavailableVaults.Contains(reference.From.Vault)
                    ? ShellRoutes.Editor(reference.TargetVault, reference.Target) : null;
                var css = unavailable ? "sb-link sb-unavailable" : "sb-link sb-broken";
                OpenTarget(renderer, create is null ? "span" : "a", css, create,
                    PreviewKey.Format(unavailable ? "unavailable" : "page", reference));
                renderer.WriteEscape(label);
                renderer.Write(create is null ? "</span>" : "</a>");
                WriteBrokenMark(renderer, true, unavailable);
            }
            if (!sameVault)
            {
                renderer.Write(" <span class=\"sb-vault\">(").WriteEscape(reference.TargetVault).Write(")</span>");
            }
        }

        private void WriteCitation(HtmlRenderer renderer, ReferenceToken token, VaultReference reference)
        {
            var visible = "@" + (reference.TargetVault == reference.From.Vault ? "" : reference.TargetVault + ":") +
                reference.Target;
            if (reference.State == ReferenceState.Resolved)
            {
                OpenTarget(renderer, "a", "sb-cite-link", ShellRoutes.Source(reference.TargetVault, reference.Target),
                    PreviewKey.Format("cite", reference));
                renderer.WriteEscape(visible).Write("</a>");
            }
            else
            {
                var unavailable = context.UnavailableVaults.Contains(reference.TargetVault);
                OpenTarget(renderer, "span", unavailable ? "sb-cite-link sb-unavailable" : "sb-cite-link sb-broken", null,
                    PreviewKey.Format(unavailable ? "unavailable" : "cite", reference));
                renderer.WriteEscape(visible).Write("</span>");
                WriteBrokenMark(renderer, true, unavailable);
            }
            // El localizador va visible, como lo escribió el autor.
            if (!string.IsNullOrEmpty(token.Locator))
            {
                renderer.Write(", <span class=\"sb-locator\">").WriteEscape(token.Locator).Write("</span>");
            }
        }

        // La imagen se sirve desde el propio sistema; si falta, se muestra su nombre marcado.
        private void WriteEmbed(HtmlRenderer renderer, ReferenceToken token, VaultReference reference)
        {
            var broken = reference.State != ReferenceState.Resolved;
            if (!broken)
            {
                renderer.Write("<img class=\"sb-embed\" loading=\"lazy\" src=\"")
                    .WriteEscapeUrl(ShellRoutes.Image(reference.TargetVault, reference.Target))
                    .Write("\" alt=\"").WriteEscape(token.Label ?? token.Target).Write("\">");
                return;
            }
            OpenTarget(renderer, "span", "sb-embed sb-broken", null, PreviewKey.Format("embed", reference));
            renderer.WriteEscape(token.Label ?? token.Target).Write("</span>");
            WriteBrokenMark(renderer, broken);
        }

        /// <summary>Abre el elemento de una referencia. Los que tienen vista previa son enfocables aunque no sean
        /// enlaces, para que el teclado y el toque también la abran.</summary>
        private static void OpenTarget(HtmlRenderer renderer, string tag, string css, string? href, string? preview)
        {
            renderer.Write('<').Write(tag).Write(" class=\"").Write(css).Write('"');
            if (tag == "a" && href is not null)
            {
                renderer.Write(" href=\"").WriteEscapeUrl(href).Write('"');
            }
            else if (preview is not null)
            {
                renderer.Write(" tabindex=\"0\"");
            }
            if (preview is not null)
            {
                renderer.Write(" data-sb-preview=\"").WriteEscape(preview).Write('"');
            }
            renderer.Write('>');
        }

        /// <summary>La marca de una referencia rota no depende solo del color: un símbolo visible y un texto para
        /// lectores de pantalla.</summary>
        private void WriteBrokenMark(HtmlRenderer renderer, bool broken, bool unavailable = false)
        {
            if (!broken)
            {
                return;
            }
            renderer.Write("<span class=\"sb-mark\" aria-hidden=\"true\">").Write(unavailable ? "⊘" : "⚠").Write("</span>");
            renderer.Write("<span class=\"visually-hidden\"> (")
                .WriteEscape(context.Text(unavailable ? "Reading_Unavailable" : "Reading_Broken")).Write(")</span>");
        }
    }
}

/// <summary>Clave de la vista previa de una referencia: viaja en <c>data-sb-preview</c> y vuelve al servidor cuando el
/// usuario pasa por encima. Solo identifica la referencia; el contenido de la vista previa se calcula al pedirla.</summary>
internal static class PreviewKey
{
    private const char Separator = '|';

    internal static string Format(string kind, VaultReference reference) =>
        string.Join(Separator, kind, reference.State, reference.TargetVault, reference.Target, reference.Section ?? "");

    internal static bool TryParse(string? value, out string kind, out ReferenceState state, out string vault,
        out string target, out string? section)
    {
        (kind, state, vault, target, section) = ("", default, "", "", null);
        var parts = value?.Split(Separator, 5);
        if (parts is not { Length: 5 } || !Enum.TryParse(parts[1], out state))
        {
            return false;
        }
        (kind, vault, target, section) = (parts[0], parts[2], parts[3], parts[4].Length == 0 ? null : parts[4]);
        return true;
    }
}
