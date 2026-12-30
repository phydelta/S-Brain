using System.Text.RegularExpressions;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace SBrain.Vault;

public sealed class VaultLoader
{
    private static readonly Regex RuleNamePattern =
        new(@"^[a-z0-9]+(-[a-z0-9]+)*$", RegexOptions.CultureInvariant);

    public VaultLoadResult LoadDirectory(string directoryPath)
    {
        if (string.IsNullOrWhiteSpace(directoryPath))
        {
            return VaultLoadResult.Failure(
                Error("directory", "$", "El directorio del vault es obligatorio.", "invalid_path"));
        }

        var vaultFilePath = Path.Combine(directoryPath, "vault.yaml");
        return LoadFile(vaultFilePath);
    }

    public VaultLoadResult LoadFile(string vaultFilePath)
    {
        if (string.IsNullOrWhiteSpace(vaultFilePath))
        {
            return VaultLoadResult.Failure(
                Error("vault.yaml", "$", "La ruta de vault.yaml es obligatoria.", "invalid_path"));
        }

        if (!File.Exists(vaultFilePath))
        {
            return VaultLoadResult.Failure(
                Error("vault.yaml", "$", "El fichero vault.yaml no existe.", "missing_file"));
        }

        return Load(() => File.OpenText(vaultFilePath));
    }

    internal VaultLoadResult LoadText(string content) => Load(() => new StringReader(content));

    private static VaultLoadResult Load(Func<TextReader> open)
    {
        try
        {
            using var reader = open();
            var yaml = GuardedYaml.Load(reader);

            if (yaml.Documents.Count != 1)
            {
                return VaultLoadResult.Failure(
                    Error("document", "$", "El fichero debe contener exactamente un documento YAML.", "invalid_yaml"));
            }

            if (yaml.Documents[0].RootNode is not YamlMappingNode root)
            {
                return VaultLoadResult.Failure(
                    Error("document", "$", "La raíz de vault.yaml debe ser un objeto YAML.", "invalid_type"));
            }

            var errors = new List<VaultValidationError>();
            ValidateUnknownKeys(root, "$", ["version", "language", "title", "home", "policy", "lint"], errors);

            if (!TryGetValue(root, "version", out var versionNode))
            {
                errors.Add(Error("version", "$.version", "El campo version es obligatorio.", "required"));
            }
            else
            {
                if (!IsIntegerOne(versionNode))
                {
                    errors.Add(Error("version", "$.version", "version debe ser el entero 1.", "unsupported_version"));
                }
            }

            if (!TryGetValue(root, "language", out var languageNode))
            {
                errors.Add(Error("language", "$.language", "El campo language es obligatorio.", "required"));
            }

            string? title = null;
            if (TryGetValue(root, "title", out var titleNode))
            {
                if (!TryGetString(titleNode, out title))
                {
                    errors.Add(Error("title", "$.title", "title debe ser una cadena YAML.", "invalid_type"));
                }
                else if (title.Length is < 1 or > 200)
                {
                    errors.Add(Error("title", "$.title", "title debe tener entre 1 y 200 caracteres.", "invalid_length"));
                }
            }

            string? home = null;
            if (TryGetValue(root, "home", out var homeNode))
            {
                if (!TryGetString(homeNode, out home))
                {
                    errors.Add(Error("home", "$.home",
                        "home debe ser una cadena YAML; un slug que parece un número o un booleano va entre comillas.", "invalid_type"));
                }
                else if (!PageNames.IsValid(home))
                {
                    errors.Add(Error("home", "$.home",
                        "home debe ser el slug de una página: minúsculas, dígitos y guiones simples, 80 caracteres como máximo, sin carpeta ni vault.",
                        "invalid_format"));
                }
            }

            string? language = null;
            if (languageNode is not null)
            {
                if (!TryGetString(languageNode, out language))
                {
                    errors.Add(Error("language", "$.language", "language debe ser una cadena YAML.", "invalid_type"));
                }
                else if (language.Length < 2)
                {
                    errors.Add(Error("language", "$.language", "language debe tener al menos 2 caracteres.", "invalid_length"));
                }
            }

            VaultPolicy? policy = null;
            if (TryGetValue(root, "policy", out var policyNode))
            {
                policy = ValidatePolicy(policyNode, errors);
            }

            VaultLint? lint = null;
            if (TryGetValue(root, "lint", out var lintNode))
            {
                lint = ValidateLint(lintNode, errors);
            }

            if (errors.Count > 0)
            {
                return VaultLoadResult.Failure(errors.Select(error => error with { Line = LineOf(root, error.Path) }).ToArray());
            }

            return VaultLoadResult.Success(new VaultConfig(1, language!, title, policy, lint, home));
        }
        // YamlDotNet lanza InvalidOperationException desde su analizador léxico (p. ej. lista sin cerrar).
        catch (Exception ex) when (ex is YamlException or InvalidOperationException)
        {
            return VaultLoadResult.Failure(
                Error("document", "$", $"YAML inválido: {ex.Message}", "invalid_yaml") with
                {
                    Line = ex is YamlException { Start.Line: > 0 } invalid ? (int)invalid.Start.Line : null
                });
        }
        catch (IOException ex)
        {
            return VaultLoadResult.Failure(
                Error("vault.yaml", "$", $"No se pudo leer vault.yaml: {ex.Message}", "read_error"));
        }
        catch (UnauthorizedAccessException ex)
        {
            return VaultLoadResult.Failure(
                Error("vault.yaml", "$", $"Acceso denegado a vault.yaml: {ex.Message}", "read_error"));
        }
    }

    /// <summary>Línea del campo de un error, o de lo más cercano que exista si falta.</summary>
    private static int LineOf(YamlNode root, string path)
    {
        var node = root;
        var line = root.Start.Line;
        foreach (var part in PathParts.Matches(path).Select(match => match.Value))
        {
            if (node is YamlSequenceNode sequence && int.TryParse(part, out var index) && index < sequence.Children.Count)
            {
                node = sequence.Children[index];
                line = node.Start.Line;
            }
            else if (node is YamlMappingNode mapping &&
                mapping.Children.FirstOrDefault(pair => pair.Key is YamlScalarNode key && key.Value == part) is { Key: { } found } pair)
            {
                (node, line) = (pair.Value, found.Start.Line);
            }
            else
            {
                break;
            }
        }
        return (int)line;
    }

    private static readonly Regex PathParts = new(@"[^.$\[\]]+", RegexOptions.CultureInvariant);

    private static VaultPolicy? ValidatePolicy(YamlNode node, List<VaultValidationError> errors)
    {
        if (node is not YamlMappingNode mapping)
        {
            errors.Add(Error("policy", "$.policy", "policy debe ser un objeto YAML.", "invalid_type"));
            return null;
        }

        ValidateUnknownKeys(mapping, "$.policy", ["operations", "page_types"], errors);

        var operations = new Dictionary<string, VaultWritePolicy>(StringComparer.Ordinal);
        if (TryGetValue(mapping, "operations", out var operationsNode))
        {
            ValidateWritePolicyMap(
                operationsNode,
                "$.policy.operations",
                "operations",
                [
                    "write_page", "ingest", "archive", "register_source",
                    "rename_page", "delete_page", "retire_source"
                ],
                operations,
                errors);
        }

        var pageTypes = new Dictionary<string, VaultWritePolicy>(StringComparer.Ordinal);
        if (TryGetValue(mapping, "page_types", out var pageTypesNode))
        {
            ValidateWritePolicyMap(
                pageTypesNode,
                "$.policy.page_types",
                "page_types",
                ["entity", "concept", "source", "synthesis", "diagram"],
                pageTypes,
                errors);
        }

        return new VaultPolicy(operations, pageTypes);
    }

    private static void ValidateWritePolicyMap(
        YamlNode node,
        string route,
        string field,
        IReadOnlyCollection<string> allowedKeys,
        IDictionary<string, VaultWritePolicy> destination,
        List<VaultValidationError> errors)
    {
        if (node is not YamlMappingNode mapping)
        {
            errors.Add(Error(field, route, $"{field} debe ser un objeto YAML.", "invalid_type"));
            return;
        }

        ValidateUnknownKeys(mapping, route, allowedKeys, errors);

        foreach (var key in allowedKeys)
        {
            if (!TryGetValue(mapping, key, out var valueNode))
            {
                continue;
            }

            if (valueNode is not YamlScalarNode scalar ||
                !TryGetPolicy(scalar, out var policy))
            {
                errors.Add(Error(key, $"{route}.{key}", "El valor debe ser \"direct\" o \"propose\".", "invalid_enum"));
                continue;
            }

            destination[key] = policy;
        }
    }

    private static VaultLint? ValidateLint(YamlNode node, List<VaultValidationError> errors)
    {
        if (node is not YamlMappingNode mapping)
        {
            errors.Add(Error("lint", "$.lint", "lint debe ser un objeto YAML.", "invalid_type"));
            return null;
        }

        ValidateUnknownKeys(mapping, "$.lint", ["exceptions"], errors);

        var exceptions = new List<VaultLintException>();
        if (!TryGetValue(mapping, "exceptions", out var exceptionsNode))
        {
            return new VaultLint(exceptions);
        }

        if (exceptionsNode is not YamlSequenceNode sequence)
        {
            errors.Add(Error("exceptions", "$.lint.exceptions", "exceptions debe ser una lista YAML.", "invalid_type"));
            return new VaultLint(exceptions);
        }

        for (var i = 0; i < sequence.Children.Count; i++)
        {
            var route = $"$.lint.exceptions[{i}]";
            var itemNode = sequence.Children[i];
            if (itemNode is not YamlMappingNode exceptionMapping)
            {
                errors.Add(Error("exception", route, "Cada excepción debe ser un objeto YAML.", "invalid_type"));
                continue;
            }

            ValidateUnknownKeys(exceptionMapping, route, ["rule", "path", "item", "reason"], errors);

            string? rule = null;
            if (!TryGetRequiredString(exceptionMapping, "rule", route, "required", errors, out rule))
            {
                rule = null;
            }
            else if (!RuleNamePattern.IsMatch(rule))
            {
                errors.Add(Error("rule", $"{route}.rule", "rule debe usar letras minúsculas, números y guiones simples.", "invalid_format"));
            }
            else if (!LintCatalog.AllowsException(rule))
            {
                errors.Add(Error("rule", $"{route}.rule",
                    $"La regla '{rule}' no admite excepciones: solo las admiten los avisos y las info del lint determinista (LINT-018).",
                    "rule_not_allowed"));
            }

            string? path = null;
            if (!TryGetRequiredString(exceptionMapping, "path", route, "invalid_length", errors, out path))
            {
                path = null;
            }

            string? item = null;
            if (TryGetValue(exceptionMapping, "item", out var itemNodeValue))
            {
                if (!TryGetString(itemNodeValue, out item) || item.Length < 1)
                {
                    errors.Add(Error("item", $"{route}.item", "item debe ser una cadena no vacía.", "invalid_length"));
                }
            }

            string? reason = null;
            if (!TryGetRequiredString(exceptionMapping, "reason", route, "invalid_length", errors, out reason))
            {
                reason = null;
            }
            else if (reason.Length > 500)
            {
                errors.Add(Error("reason", $"{route}.reason", "reason no puede superar 500 caracteres.", "invalid_length"));
            }

            if (rule is not null && path is not null && reason is not null)
            {
                exceptions.Add(new VaultLintException(rule, path, item, reason));
            }
        }

        return new VaultLint(exceptions);
    }

    private static bool TryGetRequiredString(
        YamlMappingNode mapping,
        string key,
        string route,
        string missingCode,
        List<VaultValidationError> errors,
        out string value)
    {
        if (!TryGetValue(mapping, key, out var node))
        {
            errors.Add(Error(key, $"{route}.{key}", $"El campo {key} es obligatorio.", missingCode));
            value = string.Empty;
            return false;
        }

        if (!TryGetString(node, out value) || value.Length < 1)
        {
            errors.Add(Error(key, $"{route}.{key}", $"{key} debe ser una cadena no vacía.", "invalid_length"));
            return false;
        }

        return true;
    }

    private static void ValidateUnknownKeys(
        YamlMappingNode mapping,
        string route,
        IReadOnlyCollection<string> allowedKeys,
        List<VaultValidationError> errors)
    {
        foreach (var pair in mapping.Children)
        {
            if (pair.Key is not YamlScalarNode keyNode)
            {
                errors.Add(Error("key", route, "Las claves del objeto deben ser cadenas.", "invalid_key"));
                continue;
            }

            var keyName = keyNode.Value ?? "unknown";
            if (!allowedKeys.Contains(keyName))
            {
                errors.Add(Error(
                    keyName,
                    $"{route}.{keyName}",
                    $"Campo desconocido: {keyName}",
                    "unknown_field"));
            }
        }
    }

    private static bool TryGetValue(YamlMappingNode mapping, string key, out YamlNode node)
    {
        foreach (var pair in mapping.Children)
        {
            if (pair.Key is YamlScalarNode scalar && scalar.Value == key)
            {
                node = pair.Value;
                return true;
            }
        }

        node = null!;
        return false;
    }

    private static bool IsIntegerOne(YamlNode node)
    {
        if (node is not YamlScalarNode scalar ||
            scalar.Value != "1")
        {
            return false;
        }

        var tag = scalar.Tag.ToString();
        if (scalar.Style is ScalarStyle.DoubleQuoted or ScalarStyle.SingleQuoted)
        {
            return false;
        }

        return !tag.EndsWith(":str", StringComparison.Ordinal);
    }

    private static bool TryGetString(YamlNode node, out string value)
    {
        if (node is YamlScalarNode scalar)
        {
            var tag = scalar.Tag.ToString();
            if (tag.EndsWith(":bool", StringComparison.Ordinal) ||
                tag.EndsWith(":int", StringComparison.Ordinal) ||
                tag.EndsWith(":float", StringComparison.Ordinal) ||
                tag.EndsWith(":timestamp", StringComparison.Ordinal) ||
                tag.EndsWith(":null", StringComparison.Ordinal))
            {
                value = string.Empty;
                return false;
            }

            if (scalar.Style == ScalarStyle.Plain &&
                (bool.TryParse(scalar.Value, out _) ||
                 scalar.Value is "null" or "~" or "Null" or "NULL" ||
                 int.TryParse(scalar.Value, out _) ||
                 double.TryParse(scalar.Value, out _)))
            {
                value = string.Empty;
                return false;
            }

            value = scalar.Value ?? string.Empty;
            return true;
        }

        value = string.Empty;
        return false;
    }

    private static bool TryGetPolicy(YamlScalarNode scalar, out VaultWritePolicy policy)
    {
        if (TryGetString(scalar, out var value))
        {
            if (value == "direct")
            {
                policy = VaultWritePolicy.Direct;
                return true;
            }

            if (value == "propose")
            {
                policy = VaultWritePolicy.Propose;
                return true;
            }
        }

        policy = default;
        return false;
    }

    private static VaultValidationError Error(string field, string path, string message, string code) =>
        new(field, path, message, code);
}
