using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace SBrain.Vault;

internal static partial class PageNames
{
    private const int MaxSlugLength = 80;

    [GeneratedRegex(@"\A[a-z0-9]+(?:-[a-z0-9]+)*\z", RegexOptions.CultureInvariant)]
    private static partial Regex NamePattern();

    internal static bool IsValid(string name, int maxLength = MaxSlugLength) =>
        name.Length <= maxLength && NamePattern().IsMatch(name);

    internal static string DeriveSlug(string title)
    {
        var slug = new StringBuilder();
        var needsHyphen = false;
        foreach (var rune in title.ToLowerInvariant().Normalize(NormalizationForm.FormD).EnumerateRunes())
        {
            if (Rune.GetUnicodeCategory(rune) is UnicodeCategory.NonSpacingMark or
                UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark)
            {
                continue;
            }

            if (rune.Value is >= 'a' and <= 'z' or >= '0' and <= '9')
            {
                if (needsHyphen)
                {
                    slug.Append('-');
                    needsHyphen = false;
                }

                slug.Append((char)rune.Value);
            }
            else
            {
                needsHyphen = slug.Length != 0;
            }
        }

        if (slug.Length <= MaxSlugLength)
        {
            return slug.ToString();
        }

        var lastHyphen = slug.ToString(0, MaxSlugLength).LastIndexOf('-');
        return slug.ToString(0, lastHyphen < 0 ? MaxSlugLength : lastHyphen);
    }

    internal static bool TrySplitReference(string value, string currentVault, out string vault, out string slug)
    {
        var separator = value.IndexOf(':', StringComparison.Ordinal);
        vault = separator < 0 ? currentVault : value[..separator];
        slug = separator < 0 ? value : value[(separator + 1)..];
        return (separator < 0 || IsValid(vault, 64)) && IsValid(slug);
    }
}
