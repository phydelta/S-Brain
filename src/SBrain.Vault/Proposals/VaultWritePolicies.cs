namespace SBrain.Vault;

/// <summary>Política de escritura de los agentes (§9.2): valores por defecto y decisión de confirmar o proponer.</summary>
public static class VaultWritePolicies
{
    public const string WritePage = "write_page";
    public const string Ingest = "ingest";
    public const string Archive = "archive";
    public const string RegisterSource = "register_source";
    public const string RenamePage = "rename_page";
    public const string DeletePage = "delete_page";
    public const string RetireSource = "retire_source";

    /// <summary>Cambio de las reglas del vault: no tiene clave en la política porque siempre es propuesta (PERM-004).</summary>
    public const string RulesChange = "propose_rules_change";

    /// <summary>Modo efectivo de una operación, con los valores por defecto de PERM-006.</summary>
    public static VaultWritePolicy ForOperation(VaultConfig config, string operation) =>
        config.Policy?.Operations.TryGetValue(operation, out var mode) == true ? mode
            : operation is DeletePage or RetireSource ? VaultWritePolicy.Propose : VaultWritePolicy.Direct;

    /// <summary>Modo efectivo de un tipo de página (PERM-007).</summary>
    public static VaultWritePolicy ForPageType(VaultConfig config, PageType type) =>
        config.Policy?.PageTypes.GetValueOrDefault(Key(type)) ?? VaultWritePolicy.Direct;

    internal static string Key(PageType type) => type.ToString().ToLowerInvariant();

    /// <summary>Motivo por el que una escritura de un agente queda como propuesta, o <c>null</c> si se confirma (PERM-008).
    /// Sin configuración legible se propone siempre (PERM-009).</summary>
    internal static VaultProposalReason? Decide(VaultConfig? config, string operation, IEnumerable<PageType> touched,
        bool requested)
    {
        if (operation == RulesChange)
        {
            return VaultProposalReason.Rules;
        }
        if (requested)
        {
            return VaultProposalReason.Requested;
        }
        if (config is null || ForOperation(config, operation) == VaultWritePolicy.Propose)
        {
            return VaultProposalReason.Operation;
        }
        return touched.Any(type => ForPageType(config, type) == VaultWritePolicy.Propose) ? VaultProposalReason.PageType : null;
    }
}
