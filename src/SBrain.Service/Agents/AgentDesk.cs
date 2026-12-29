using System.Security.Claims;

namespace SBrain.Service;

/// <summary>Marcador de los recursos de texto de la vista de tokens (<c>Resources/AgentsTexts*.resx</c>, UI-008).</summary>
public sealed class AgentsTexts;

/// <summary>Emisión de tokens de API desde la web (SEC-016, SEC-019), con las mismas reglas para la vista y para
/// <c>/owner/agents</c>.</summary>
internal sealed class AgentDesk(InstallationState state, VaultInstallation installation, TimeProvider clock)
{
    /// <summary>Caducidades que se pueden elegir, en días; <c>null</c>, ninguna (SEC-019).</summary>
    internal static readonly IReadOnlyList<int?> Expiries = [30, 90, 365, null];

    public DateTimeOffset Now => clock.GetUtcNow();

    /// <summary>La sesión sigue valiendo. Un circuito abierto no vuelve a pasar por la cookie, así que se comprueba antes de
    /// cada cambio: tras cambiar la contraseña, una pestaña antigua no puede emitir tokens (SEC-008, SEC-011).</summary>
    public bool IsCurrent(ClaimsPrincipal owner) =>
        long.TryParse(owner.FindFirstValue("sbrain_epoch"), out var epoch) && epoch == state.PasswordEpoch();

    public IReadOnlyList<ApiAgentStatus> List() => state.ListAgents();

    public bool Revoke(string name) => state.RevokeAgent(name);

    public AgentIssue Issue(string name, int? expiryDays)
    {
        if (!InstallationState.IsValidAgentName(name) || !Expiries.Contains(expiryDays))
        {
            return new(null, AgentIssueProblem.Invalid);
        }
        if (installation.StorageProblem() is not null)
        {
            return new(null, AgentIssueProblem.StorageFull);
        }
        return state.IssueAgent(name, expiryDays, clock.GetUtcNow()) is { } token
            ? new(token, null)
            : new(null, AgentIssueProblem.NameTaken);
    }
}

internal enum AgentIssueProblem { Invalid, NameTaken, StorageFull }

/// <summary>Resultado de emitir un token: su valor, que no se vuelve a poder leer (SEC-017), o el motivo del rechazo.</summary>
internal sealed record AgentIssue(string? Token, AgentIssueProblem? Problem);
