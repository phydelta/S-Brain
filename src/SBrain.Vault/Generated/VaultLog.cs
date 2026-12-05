using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace SBrain.Vault;

public enum VaultLogOperation { Ingest, Query, Register, Retire, Rename, Delete }

public sealed record VaultLogEntry(
    DateOnly Date, string Operation, string Title, IReadOnlyDictionary<string, string> Fields, int LineNumber);

public sealed record VaultLogReadResult(bool IsValid, IReadOnlyList<VaultLogEntry> Entries);

public static partial class VaultLog
{
    private const string SpanishNotice = "> Lo escribe S-Brain al confirmar cada operación. No lo edites.";
    private const string EnglishNotice = "> Written by S-Brain when each operation is committed. Do not edit.";

    private enum ValueKind { Name, Text, Names, Paths, References, PagePath }

    private sealed record Field(string Name, ValueKind Kind, bool Required = false);

    private static readonly Field Source = new("source", ValueKind.Name, true);
    private static readonly Field Created = new("created", ValueKind.Names);
    private static readonly Field Modified = new("modified", ValueKind.Names);
    private static readonly Field ReferencedBy = new("referenced-by", ValueKind.References);

    internal static byte[] Initial(DiscoveredVault vault) => PageDocument.Utf8.GetBytes(VaultFiles.IsSpanish(vault)
        ? $"# Registro — {VaultFiles.Title(vault)}\n\n{SpanishNotice}\n"
        : $"# Log — {VaultFiles.Title(vault)}\n\n{EnglishNotice}\n");

    public static byte[] Append(DiscoveredVault vault, byte[]? current, DateOnly date, VaultLogOperation operation,
        string title, IReadOnlyDictionary<string, string> fields)
    {
        ArgumentNullException.ThrowIfNull(fields);
        var prefix = operation.ToString().ToLowerInvariant();
        if (!TryGrammar(prefix, title, fields, out var ordered))
        {
            throw new ArgumentException($"La entrada '{prefix}' no cumple la gramática de log.md.", nameof(fields));
        }

        var entry = new StringBuilder(current is { Length: > 0 } && current[^1] != (byte)'\n' ? "\n\n" : "\n")
            .Append("## [").Append(date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Append("] ")
            .Append(prefix).Append(" | ").Append(title).Append('\n');
        if (ordered.Count > 0)
        {
            entry.Append('\n');
            foreach (var (key, value) in ordered)
            {
                entry.Append("- ").Append(key).Append(": ").Append(value).Append('\n');
            }
        }

        var bytes = PageDocument.Utf8.GetBytes(entry.ToString());
        return [.. current ?? Initial(vault), .. bytes];
    }

    internal static bool IsValidEntry(VaultLogOperation operation, string title, IReadOnlyDictionary<string, string> fields) =>
        TryGrammar(operation.ToString().ToLowerInvariant(), title, fields, out _);

    /// <summary>Indica si una entrada leída cumple la gramática de IDX-017 con sus campos en orden canónico.</summary>
    internal static bool IsValidEntry(VaultLogEntry entry) =>
        TryGrammar(entry.Operation, entry.Title, entry.Fields, out var ordered) && entry.Fields.SequenceEqual(ordered);

    /// <summary>Campos cuyo valor es una lista separada por ", " (IDX-017).</summary>
    internal static bool IsListField(string name) =>
        name is "created" or "modified" or "assets" or "referenced-by" or "rewritten";

    public static VaultLogReadResult Read(ReadOnlySpan<byte> content)
    {
        string markdown;
        var valid = true;
        try
        {
            markdown = PageDocument.Utf8.GetString(content);
        }
        catch (DecoderFallbackException)
        {
            markdown = Encoding.UTF8.GetString(content);
            valid = false;
        }

        valid &= !markdown.Contains('\r');
        var lines = markdown.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');
        valid &= lines.Length >= 4 && lines[1].Length == 0 && lines[^1].Length == 0 &&
            (Preamble(lines[0], "# Registro — ") && lines[2] == SpanishNotice ||
             Preamble(lines[0], "# Log — ") && lines[2] == EnglishNotice);

        var entries = new List<VaultLogEntry>();
        var first = -1;
        for (var next = 0; next < lines.Length; next++)
        {
            if (!lines[next].StartsWith("## ", StringComparison.Ordinal))
            {
                continue;
            }

            if (first >= 0)
            {
                ReadEntry(first, next - 1);
            }
            else
            {
                valid &= next == 4;
            }

            first = next;
        }

        if (first >= 0)
        {
            ReadEntry(first, lines.Length - 1);
        }
        else
        {
            valid &= lines.Length == 4;
        }

        return new(valid, entries.AsReadOnly());

        void ReadEntry(int start, int end)
        {
            valid &= lines[end].Length == 0;
            if (lines[end].Length != 0)
            {
                end++;
            }

            var heading = Heading().Match(lines[start]);
            if (!heading.Success || !DateOnly.TryParseExact(heading.Groups[1].Value, "yyyy-MM-dd",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            {
                valid = false;
                return;
            }

            var prefix = heading.Groups[2].Value;
            var title = heading.Groups[3].Value;
            var fields = new Dictionary<string, string>(StringComparer.Ordinal);
            if (end > start + 1)
            {
                valid &= end > start + 2 && lines[start + 1].Length == 0;
                for (var i = start + (lines[start + 1].Length == 0 ? 2 : 1); i < end; i++)
                {
                    var line = FieldLine().Match(lines[i]);
                    valid &= line.Success && fields.TryAdd(line.Groups[1].Value, line.Groups[2].Value);
                }
            }

            valid &= TryGrammar(prefix, title, fields, out var ordered) && fields.SequenceEqual(ordered);
            entries.Add(new(date, prefix, title,
                new System.Collections.ObjectModel.ReadOnlyDictionary<string, string>(fields), start + 1));
        }
    }

    private static bool Preamble(string line, string prefix) =>
        line.StartsWith(prefix, StringComparison.Ordinal) && IsText(line[prefix.Length..]);

    private static bool TryGrammar(string operation, string title, IReadOnlyDictionary<string, string> fields,
        out List<KeyValuePair<string, string>> ordered)
    {
        ordered = [];
        if (!IsText(title))
        {
            return false;
        }

        Field[] grammar;
        switch (operation)
        {
            case "ingest":
                grammar = [Source, Created, Modified, new("assets", ValueKind.Paths), new("summary", ValueKind.Text)];
                break;
            case "query":
                grammar = [new("question", ValueKind.Text, true), new("answer", ValueKind.Name, true), Created, Modified];
                break;
            case "register" when IsRawPath(title) && !SourcePaths.IsAsset(title) &&
                fields.TryGetValue("source", out var citeKey) && citeKey == title[(title.LastIndexOf('/') + 1)..title.LastIndexOf('.')]:
                grammar = [Source];
                break;
            case "retire" when IsRawPath(title):
                grammar = SourcePaths.IsAsset(title) ? [ReferencedBy] : [Source, ReferencedBy];
                break;
            case "rename":
                grammar = [new("from", ValueKind.PagePath, true), new("to", ValueKind.PagePath, true),
                    new("rewritten", ValueKind.References)];
                break;
            case "delete":
                grammar = [new("path", ValueKind.PagePath, true), ReferencedBy];
                break;
            default:
                return false;
        }

        foreach (var field in grammar)
        {
            if (!fields.TryGetValue(field.Name, out var value))
            {
                if (field.Required)
                {
                    return false;
                }

                continue;
            }

            var list = field.Kind is ValueKind.Names or ValueKind.Paths or ValueKind.References;
            if (!IsText(value) || (list ? !ValidateList(field.Kind, value) : !ValidateValue(field.Kind, value)))
            {
                return false;
            }

            ordered.Add(KeyValuePair.Create(field.Name, list
                ? string.Join(", ", value.Split(", ").Order(StringComparer.Ordinal)) : value));
        }

        return fields.Count == ordered.Count;
    }

    private static bool ValidateList(ValueKind kind, string value) =>
        value.Split(", ").All(item => ValidateValue(kind, item));

    private static bool ValidateValue(ValueKind kind, string value) => kind switch
    {
        ValueKind.Name or ValueKind.Names => PageNames.IsValid(value),
        ValueKind.Text => IsText(value),
        ValueKind.Paths => IsPath(value, segment => PageNames.IsValid(segment), segment => PageNames.IsValid(segment)),
        ValueKind.PagePath => value.StartsWith("wiki/", StringComparison.Ordinal) &&
            IsPath(value[5..], segment => PageNames.IsValid(segment), extension => extension == "md"),
        ValueKind.References => PageNames.TrySplitReference(value, "", out _, out _),
        _ => false
    };

    // El registro de fuentes admite subcarpetas portables con grafías externas.
    private static bool IsRawPath(string value) => value.StartsWith("raw/", StringComparison.Ordinal) &&
        IsPath(value[4..], SourcePaths.IsPortableSegment, SourcePaths.IsExtension);

    private static bool IsPath(string value, Func<string, bool> segment, Func<string, bool> extension)
    {
        var parts = value.Split('/');
        var dot = parts[^1].LastIndexOf('.');
        return dot > 0 && parts.Take(parts.Length - 1).All(segment) &&
            segment(parts[^1][..dot]) && extension(parts[^1][(dot + 1)..]);
    }

    private static bool IsText(string? value) => !string.IsNullOrEmpty(value) &&
        !value.Contains('\0') && value == VaultFiles.SingleLine(value);

    [GeneratedRegex(@"\A## \[([0-9]{4}-[0-9]{2}-[0-9]{2})\] ([a-z0-9]+(?:-[a-z0-9]+)*) \| (.+)\z")]
    private static partial Regex Heading();

    [GeneratedRegex(@"\A- ([a-z0-9]+(?:-[a-z0-9]+)*): (.+)\z")]
    private static partial Regex FieldLine();
}
