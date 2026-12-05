using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace SBrain.Service;

internal sealed class AgentAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger, UrlEncoder encoder, InstallationState state, TimeProvider clock)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    internal const string SchemeName = "Bearer";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!AuthenticationHeaderValue.TryParse(Request.Headers.Authorization, out var authorization) ||
            authorization is not { Parameter: { Length: >= 47 and <= 260 } token } ||
            !SchemeName.Equals(authorization.Scheme, StringComparison.OrdinalIgnoreCase) ||
            !token.StartsWith("sbk_", StringComparison.Ordinal) ||
            token.AsSpan(4).ContainsAnyExcept("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-_"))
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }
        var agent = state.AuthenticateAgent(token, clock.GetUtcNow());
        return Task.FromResult(agent is null
            ? AuthenticateResult.Fail("Credencial de agente no válida.")
            : AuthenticateResult.Success(new AuthenticationTicket(
                new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, agent)], SchemeName)), SchemeName)));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.Headers.WWWAuthenticate = SchemeName;
        return ApiErrors.Result("unauthorized", "Se requiere una credencial de agente válida.").ExecuteAsync(Context);
    }
}
