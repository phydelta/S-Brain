using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;
using UglyToad.PdfPig.Exceptions;
using UglyToad.PdfPig.Fonts;

namespace SBrain.Vault;

public sealed record SourceTextPart(int? Page, string Text);

public sealed record SourceTextResult(
    IReadOnlyList<SourceTextPart> Parts, int TotalCharacters, int? TotalPages,
    string? NoTextReason = null, int? NextOffset = null, int? NextPage = null)
{
    public bool HasText => NoTextReason is null;

    internal static SourceTextResult From(IReadOnlyList<SourceTextPart> parts, int? pages, bool verbatim = false)
    {
        if (parts.All(part => verbatim ? part.Text.Length == 0 : string.IsNullOrWhiteSpace(part.Text)))
        {
            return new([], 0, pages, pages is null ? "El fichero no contiene texto." : "El PDF no contiene capa de texto.");
        }

        return new(parts, parts.Sum(part => part.Text.EnumerateRunes().Count()), pages);
    }

    public SourceTextResult ByPages(int fromPage, int toPage)
    {
        if (TotalPages is not int pages)
        {
            throw new InvalidOperationException("La fuente no tiene páginas.");
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(fromPage, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(toPage, fromPage);
        return this with
        {
            Parts = Parts.Where(part => part.Page >= fromPage && part.Page <= toPage).ToArray(),
            NextPage = toPage < pages ? toPage + 1 : null,
            NextOffset = null
        };
    }

    public SourceTextResult ByCharacters(int offset, int maxCharacters)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxCharacters, 1);
        var parts = new List<SourceTextPart>();
        var skip = offset;
        var remaining = maxCharacters;
        foreach (var part in Parts)
        {
            if (remaining == 0)
            {
                break;
            }

            var text = new StringBuilder();
            foreach (var rune in part.Text.EnumerateRunes())
            {
                if (skip > 0)
                {
                    skip--;
                }
                else
                {
                    text.Append(rune);
                    if (--remaining == 0)
                    {
                        break;
                    }
                }
            }

            if (text.Length > 0)
            {
                parts.Add(new SourceTextPart(part.Page, text.ToString()));
            }
        }

        var end = (long)offset + maxCharacters;
        return this with { Parts = parts.AsReadOnly(), NextOffset = end < TotalCharacters ? (int)end : null, NextPage = null };
    }
}

internal static partial class SourceTextExtractor
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private static readonly XNamespace Word = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace StrictWord = "http://purl.oclc.org/ooxml/wordprocessingml/main";
    private static readonly XNamespace Relationships = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly HashSet<string> BlockElements = new(StringComparer.Ordinal)
    {
        "address", "article", "aside", "blockquote", "br", "dd", "div", "dl", "dt", "fieldset", "figcaption", "figure",
        "footer", "form", "h1", "h2", "h3", "h4", "h5", "h6", "header", "hr", "li", "main", "nav", "ol", "p",
        "pre", "section", "table", "td", "th", "tr", "ul"
    };

    internal static SourceTextResult Extract(string extension, Stream content)
    {
        try
        {
            return extension switch
            {
                "pdf" => ReadPdf(content),
                "docx" => SourceTextResult.From([new(null, ReadWord(content))], null),
                "htm" or "html" => SourceTextResult.From([new(null, ReadHtml(ReadUtf8(content)))], null),
                _ when SourcePaths.IsText(extension) => SourceTextResult.From([new(null, ReadUtf8(content))], null, verbatim: true),
                _ => new([], 0, null, "El formato no tiene extractor de texto.")
            };
        }
        catch (DecoderFallbackException)
        {
            return new([], 0, null, "El fichero no contiene UTF-8 válido.");
        }
        catch (PdfDocumentEncryptedException)
        {
            return new([], 0, null, "El PDF está cifrado y no puede extraerse sin contraseña.");
        }
        catch (Exception error) when (error is PdfDocumentFormatException or PdfDocumentStackDepthException or
            CorruptCompressedDataException or InvalidFontFormatException or InvalidDataException or XmlException or
            NotSupportedException or FormatException or ArgumentException or InvalidOperationException or IndexOutOfRangeException
            or EndOfStreamException)
        {
            return new([], 0, null, $"No se pudo extraer el texto: fichero dañado o no compatible ({error.Message}).");
        }
    }

    private static string ReadUtf8(Stream content)
    {
        using var buffer = new MemoryStream();
        content.CopyTo(buffer);
        var data = buffer.GetBuffer().AsSpan(0, checked((int)buffer.Length));
        return StrictUtf8.GetString(data.StartsWith(Encoding.UTF8.Preamble) ? data[3..] : data);
    }

    private static SourceTextResult ReadPdf(Stream content)
    {
        using var document = PdfDocument.Open(content);
        var parts = document.GetPages()
            .Select(page => new SourceTextPart(page.Number, ContentOrderTextExtractor.GetText(page)))
            .ToArray();
        return SourceTextResult.From(parts, document.NumberOfPages);
    }

    private static string ReadWord(Stream content)
    {
        using var archive = new ZipArchive(content, ZipArchiveMode.Read, leaveOpen: true);
        var relationship = ReadXml(archive, "_rels/.rels").Root?.Elements(Relationships + "Relationship")
            .FirstOrDefault(element => (string?)element.Attribute("Type") is
                "http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" or
                "http://purl.oclc.org/ooxml/officeDocument/relationships/officeDocument");
        if (relationship is null || (string?)relationship.Attribute("TargetMode") == "External" ||
            (string?)relationship.Attribute("Target") is not string target)
        {
            throw new InvalidDataException("No se encontró el documento principal interno de DOCX.");
        }

        var root = ReadXml(archive, Uri.UnescapeDataString(target).TrimStart('/')).Root;
        var ns = root?.Name.Namespace;
        var body = ns == Word || ns == StrictWord ? root?.Element(ns + "body") : null;
        if (body is null)
        {
            throw new InvalidDataException("El documento DOCX no contiene un cuerpo válido.");
        }

        return string.Join('\n', body.Descendants(ns! + "p").Select(paragraph =>
            string.Concat(paragraph.Descendants().Where(element =>
                    element.Ancestors(ns! + "p").FirstOrDefault() == paragraph)
                .Select(element => element.Name.LocalName switch
                {
                    "t" when element.Name.Namespace == ns => element.Value,
                    "tab" when element.Name.Namespace == ns => "\t",
                    "br" or "cr" when element.Name.Namespace == ns => "\n",
                    _ => string.Empty
                }))));
    }

    private static XDocument ReadXml(ZipArchive archive, string path)
    {
        var entry = archive.GetEntry(path) ?? throw new InvalidDataException($"Falta la parte DOCX '{path}'.");
        using var part = entry.Open();
        using var reader = XmlReader.Create(part, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = 32 * 1024 * 1024
        });
        return XDocument.Load(reader, LoadOptions.PreserveWhitespace);
    }

    private static string ReadHtml(string html)
    {
        using var document = new HtmlParser().ParseDocument(html);
        var text = new StringBuilder();
        var pending = new Stack<(INode Node, bool End)>();
        if (document.Body is { } body)
        {
            pending.Push((body, false));
        }

        while (pending.TryPop(out var item))
        {
            if (item.Node is IText nodeText)
            {
                text.Append(nodeText.Data);
                continue;
            }

            if (item.Node is not IElement element ||
                element.LocalName is "script" or "style" or "template" or "noscript" || element.HasAttribute("hidden"))
            {
                continue;
            }

            if (BlockElements.Contains(element.LocalName))
            {
                text.Append(' ');
                if (!item.End)
                {
                    pending.Push((element, true));
                }
            }

            if (!item.End)
            {
                foreach (var child in element.ChildNodes.Reverse())
                {
                    pending.Push((child, false));
                }
            }
        }

        return Whitespace().Replace(text.ToString(), " ").Trim();
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
