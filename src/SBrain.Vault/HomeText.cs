using System.Text;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.RepresentationModel;

namespace SBrain.Vault;

/// <summary>Cambia la página de entrada en los bytes de <c>vault.yaml</c> (REPO-024) sin tocar el resto: conserva
/// comentarios, formato, finales de línea y BOM.</summary>
internal static class HomeText
{
    /// <returns>El fichero nuevo, o <c>null</c> si no se puede cambiar solo <c>home</c> y hay que editarlo a mano.</returns>
    internal static byte[]? Replace(byte[] marker, string slug, string newSlug)
    {
        string text;
        try
        {
            text = PageDocument.Utf8.GetString(marker);
        }
        catch (DecoderFallbackException)
        {
            return null;
        }
        var bom = text.StartsWith('\uFEFF') ? "\uFEFF" : "";
        text = text[bom.Length..];
        if (new VaultLoader().LoadText(text).Config?.Home != slug || Value(text) is not var (start, end))
        {
            return null;
        }

        // Primero dentro del valor, para conservar sus comillas o su ancla. Entre comillas, porque un slug como «2026» no es
        // una cadena sin ellas.
        var at = text.LastIndexOf(slug, end - 1, end - start, StringComparison.Ordinal);
        string[] candidates =
        [
            .. at < 0 ? Array.Empty<string>() : [text[..at] + newSlug + text[(at + slug.Length)..], text[..at] + $"\"{newSlug}\"" + text[(at + slug.Length)..]],
            text[..start] + $"\"{newSlug}\"" + text[end..]
        ];
        // La edición es sobre el texto: solo vale si al leerla cambia exactamente lo que se pide.
        return candidates.FirstOrDefault(candidate => new VaultLoader().LoadText(candidate).Config?.Home == newSlug &&
            SameExceptHome(text, candidate)) is { } result ? PageDocument.Utf8.GetBytes(bom + result) : null;
    }

    /// <summary>Dónde está el valor de <c>home</c>. Se busca en los eventos porque un alias se lee como el nodo al que
    /// apunta, que está en otro sitio.</summary>
    private static (int Start, int End)? Value(string text)
    {
        var parser = new Parser(new StringReader(text));
        var depth = 0;
        var key = true;
        while (parser.MoveNext())
        {
            var item = parser.Current!;
            // Dentro de la raíz: documento y mapa abiertos, además del flujo.
            if (depth == 3 && item is (NodeEvent or AnchorAlias))
            {
                if (key && item is Scalar { Value: "home" })
                {
                    parser.MoveNext();
                    return ((int)parser.Current!.Start.Index, (int)parser.Current.End.Index);
                }
                key = !key;
            }
            depth += item.NestingIncrease;
        }
        return null;
    }

    private static bool SameExceptHome(string one, string other)
    {
        var (before, after) = (Root(one), Root(other));
        return before.Count == after.Count && before.All(pair => IsHome(pair.Key) || after.TryGetValue(pair.Key, out var value) &&
            value.Equals(pair.Value));

        static IDictionary<YamlNode, YamlNode> Root(string text) =>
            ((YamlMappingNode)GuardedYaml.Load(new StringReader(text)).Documents[0].RootNode).Children;
        static bool IsHome(YamlNode key) => key is YamlScalarNode { Value: "home" };
    }
}
