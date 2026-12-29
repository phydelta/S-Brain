using System.Text.Json;
using Microsoft.JSInterop;

namespace SBrain.Service;

/// <summary>Página vista hace poco. Sin el título: se lee del vault, y así no se guarda contenido de más.</summary>
internal sealed record RecentPage(string Vault, string Slug);

/// <summary>
/// Páginas vistas hace poco (UI-062, UI-076), en una cookie del navegador: el servicio no las guarda y puede borrarlas él mismo
/// al cerrar la sesión, sin depender de JavaScript. Las demás preferencias (tema y navegación oculta) las guarda
/// <c>ThemeState</c> (<see cref="WebTheme.StorageKey"/>) y no se borran.
/// </summary>
internal sealed class RecentPages(IJSRuntime js)
{
    internal const string CookieName = "sbrain-recent";

    /// <summary>Tres que se ofrecen más la abierta, que no cuenta.</summary>
    internal const int PerVault = 4;

    // Un navegador descarta en silencio una cookie de más de 4096 bytes, con su nombre y sus atributos.
    internal const int MaxLength = 3500;
    private const string DocumentCookie = "document.cookie";

    /// <summary>Lee las páginas, de la más reciente a la más antigua. Necesita el navegador: tras el primer render.</summary>
    internal async Task<IReadOnlyList<RecentPage>> ReadAsync()
    {
        try
        {
            return Parse(await js.GetValueAsync<string>(DocumentCookie));
        }
        catch (JSDisconnectedException)
        {
            return [];
        }
    }

    /// <summary>Pone la página la primera. Parte de lo que hay en el navegador, que puede haber cambiado en otra pestaña.</summary>
    internal async Task AddAsync(RecentPage page, bool secure)
    {
        var value = Serialize([page, .. await ReadAsync()]);
        try
        {
            await js.SetValueAsync(DocumentCookie, $"{CookieName}={value}; path=/; max-age=31536000; samesite=strict{(secure ? "; secure" : "")}");
        }
        catch (JSDisconnectedException)
        {
            // La página se ha cerrado: quedan las que había.
        }
    }

    /// <summary>Borra las páginas al cerrar la sesión.</summary>
    internal static void Forget(HttpContext context) => context.Response.Cookies.Delete(CookieName);

    /// <summary>Interpreta la cabecera o <c>document.cookie</c>. Un valor ajeno o dañado equivale a no tener páginas.</summary>
    internal static IReadOnlyList<RecentPage> Parse(string? cookies)
    {
        var prefix = CookieName + "=";
        var value = cookies?.Split(';', StringSplitOptions.TrimEntries).FirstOrDefault(cookie => cookie.StartsWith(prefix, StringComparison.Ordinal));
        try
        {
            return value is null ? [] : [.. (JsonSerializer.Deserialize<string[][]>(Uri.UnescapeDataString(value[prefix.Length..])) ?? [])
                .Where(entry => entry is [{ Length: > 0 }, { Length: > 0 }]).Select(entry => new RecentPage(entry[0], entry[1]))];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>Valor de la cookie: sin repetidas, con las últimas de cada vault y sin las más antiguas que no quepan.</summary>
    internal static string Serialize(IEnumerable<RecentPage> pages)
    {
        var kept = pages.Distinct().GroupBy(page => page.Vault, StringComparer.Ordinal).SelectMany(vault => vault.Take(PerVault)).ToHashSet();
        var entries = pages.Distinct().Where(kept.Contains).Select(page => new[] { page.Vault, page.Slug }).ToList();
        string value;
        while ((value = Uri.EscapeDataString(JsonSerializer.Serialize(entries))).Length > MaxLength)
        {
            entries.RemoveAt(entries.Count - 1);
        }
        return value;
    }
}
