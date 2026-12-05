using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace SBrain.Vault;

internal static partial class SourcePaths
{
    internal static readonly string[] TextExtensions =
        ["md", "txt", "csv", "tsv", "json", "yaml", "yml", "xml", "html", "htm", "svg", "bib", "srt", "vtt"];

    internal static readonly string[] AttributeRules =
    [
        "/*/raw/** filter=lfs diff=lfs merge=lfs -text",
        .. TextExtensions.Select(extension => $"/*/raw/**/*.{extension} !filter !merge diff -text")
    ];

    internal static bool IsText(string extension) => Array.IndexOf(TextExtensions, extension) >= 0;

    internal static bool IsAsset(string relativePath) => relativePath.StartsWith("raw/assets/", StringComparison.Ordinal);

    internal static string Extension(string name) => Path.GetExtension(name).TrimStart('.');

    internal static bool IsSlug(string value) => value.Length is >= 1 and <= 80 && SlugPattern().IsMatch(value);

    internal static bool IsExtension(string value) => ExtensionPattern().IsMatch(value);

    internal static bool IsPortableSegment(string value) =>
        value.Length > 0 && value is not "." and not ".." &&
        !value.EndsWith('.') && !value.EndsWith(' ') &&
        value.All(character => character >= ' ' && !"\\/:*?\"<>|".Contains(character)) &&
        !value.Equals(".git", StringComparison.OrdinalIgnoreCase) &&
        !WindowsDevicePattern().IsMatch(value);

    internal static bool HasAttributes(string attributes)
    {
        var lines = attributes.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => string.Join(' ', line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)))
            .ToHashSet(StringComparer.Ordinal);
        return AttributeRules.All(lines.Contains);
    }

    internal static string AdditionalAttributes(string current) => HasAttributes(current) ? "" :
        (current.Length == 0 || current.EndsWith('\n') ? "" : "\n") +
        "\n# S-Brain: almacenamiento de raw/ (BIN-001 a BIN-005)\n" +
        string.Join('\n', AttributeRules) + "\n";

    internal static string DeriveSlug(string name)
    {
        var withoutMarks = new StringBuilder();
        foreach (var rune in name.ToLowerInvariant().Normalize(NormalizationForm.FormD).EnumerateRunes())
        {
            if (Rune.GetUnicodeCategory(rune) is not (UnicodeCategory.NonSpacingMark or
                UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark))
            {
                withoutMarks.Append(rune);
            }
        }

        var slug = NonSlugCharacters().Replace(withoutMarks.ToString(), "-").Trim('-');
        if (slug.Length <= 80)
        {
            return slug;
        }

        var separator = slug.LastIndexOf('-', 79);
        return slug[..(separator < 0 ? 80 : separator)];
    }

    [GeneratedRegex(@"\A[a-z0-9]+(-[a-z0-9]+)*\z", RegexOptions.CultureInvariant)]
    private static partial Regex SlugPattern();

    [GeneratedRegex(@"\A[a-z0-9]{1,10}\z", RegexOptions.CultureInvariant)]
    private static partial Regex ExtensionPattern();

    [GeneratedRegex("[^a-z0-9]+", RegexOptions.CultureInvariant)]
    private static partial Regex NonSlugCharacters();

    [GeneratedRegex(@"\A(con|prn|aux|nul|com[1-9¹²³]|lpt[1-9¹²³])(\.|\z)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex WindowsDevicePattern();
}
