using System.Text;
using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using SBrain.Vault;

namespace SBrain.Service;

/// <summary>Texto que rodea a cada wikilink del cuerpo de una página, sin sintaxis markdown (UI-070).</summary>
internal static class LinkContext
{
    /// <summary>Máximo de caracteres del contexto, contando los puntos suspensivos.</summary>
    internal const int MaxLength = 200;

    /// <summary>Contexto de cada wikilink por su posición en el Markdown completo, la misma que da
    /// <see cref="VaultReference.Position"/>. El texto es el de su párrafo o encabezado; en una tabla, el de su fila.</summary>
    /// <param name="titleOf">Título de una página (vault, slug), o <c>null</c> si no se conoce.</param>
    internal static IReadOnlyDictionary<(int Line, int Column), string> Read(string vault, VaultPage page, Func<string, string, string?> titleOf)
    {
        var contexts = new Dictionary<(int, int), string>();
        foreach (var block in Markdown.Parse(page.Body, PageRenderer.Pipeline).Descendants<Block>())
        {
            var leaves = block switch
            {
                Markdig.Extensions.Tables.TableRow row => row.Descendants<LeafBlock>().ToArray(),
                LeafBlock leaf when !InTable(leaf) => [leaf],
                _ => []
            };
            var text = new StringBuilder();
            var links = new List<(ReferenceToken Token, int Start, int Length)>();
            foreach (var leaf in leaves)
            {
                if (text.Length > 0)
                {
                    text.Append(" · ");
                }
                foreach (var inline in leaf.Inline?.Descendants<Inline>() ?? [])
                {
                    Append(inline);
                }
            }
            if (links.Count > 0)
            {
                var plain = text.ToString();
                foreach (var (token, start, length) in links)
                {
                    contexts[(token.Line + page.BodyStartLine, token.Column + 1)] = Crop(plain, start, length);
                }
            }

            void Append(Inline inline)
            {
                switch (inline)
                {
                    case LiteralInline literal:
                        text.Append(literal.Content.AsSpan());
                        break;
                    case CodeInline code:
                        text.Append(code.Content);
                        break;
                    case AutolinkInline link:
                        text.Append(link.Url);
                        break;
                    case HtmlEntityInline entity:
                        text.Append(entity.Transcoded.AsSpan());
                        break;
                    case LineBreakInline:
                        text.Append(' ');
                        break;
                    case ReferenceMarkdown.ReferenceInline reference:
                        foreach (var token in reference.Tokens)
                        {
                            AppendReference(token);
                        }
                        break;
                }
            }

            void AppendReference(ReferenceToken token)
            {
                if (token.Vault is null)
                {
                    // Una apertura que no llegó a ser referencia es texto.
                    text.Append(token.Target);
                }
                else if (token.Kind == ReferenceKind.Wikilink)
                {
                    var label = token.Label ?? titleOf(token.Vault.Length == 0 ? vault : token.Vault, token.Target) ?? token.Target;
                    links.Add((token, text.Length, label.Length));
                    text.Append(label);
                }
                else if (token.Kind == ReferenceKind.Citation)
                {
                    // La cita se omite, con el espacio que la separa de la frase.
                    while (text.Length > 0 && text[^1] == ' ')
                    {
                        text.Length--;
                    }
                }
                else
                {
                    text.Append(token.Label);
                }
            }
        }
        return contexts;
    }

    /// <summary>Recorta <paramref name="text"/> alrededor del enlace, sin partir palabras si se puede.</summary>
    internal static string Crop(string text, int start, int length)
    {
        if (text.Length <= MaxLength)
        {
            return text.Trim();
        }
        const int room = MaxLength - 2;
        // Al omitir una cita se recorta el texto, y un enlace en blanco puede quedar más allá del final.
        start = Math.Min(start, text.Length);
        length = Math.Min(length, text.Length - start);
        var from = Math.Clamp(start - Math.Max(0, room - length) / 2, 0, text.Length - room);
        var to = from + room;
        if (from > 0)
        {
            var space = text.IndexOf(' ', from - 1, Math.Max(0, start - from + 1));
            from = space >= 0 ? space + 1 : char.IsLowSurrogate(text[from]) ? from + 1 : from;
        }
        if (to < text.Length)
        {
            var end = Math.Min(start + length, to);
            var space = text.LastIndexOf(' ', to, to - end + 1);
            to = space > from ? space : char.IsLowSurrogate(text[to]) ? to - 1 : to;
        }
        return (from > 0 ? "…" : "") + text[from..to].Trim() + (to < text.Length ? "…" : "");
    }

    private static bool InTable(Block block)
    {
        for (var parent = block.Parent; parent is not null; parent = parent.Parent)
        {
            if (parent is Markdig.Extensions.Tables.TableRow)
            {
                return true;
            }
        }
        return false;
    }
}
