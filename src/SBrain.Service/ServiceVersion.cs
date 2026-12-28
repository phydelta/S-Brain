using System.Reflection;

namespace SBrain.Service;

internal static class ServiceVersion
{
    internal const string Api = "1.0";
    internal const string ApiPath = "/api/v1";
    internal const string McpContract = "1.0";

    /// <summary>Versión del sistema (DEP-045), con el sufijo de una versión preliminar y sin el commit de la compilación.</summary>
    internal static string System { get; } =
        typeof(ServiceVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!
            .InformationalVersion.Split('+')[0];
}
