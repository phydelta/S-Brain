namespace SBrain.Service;

internal static class ServiceVersion
{
    internal const string Api = "1.0";
    internal const string ApiPath = "/api/v1";
    internal const string McpContract = "0.3";

    internal static string System { get; } =
        typeof(ServiceVersion).Assembly.GetName().Version!.ToString(3);
}
