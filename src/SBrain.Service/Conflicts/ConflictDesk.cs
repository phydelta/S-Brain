using System.Text;
using SBrain.Vault;

namespace SBrain.Service;

/// <summary>Marcador de los recursos de texto de los conflictos (<c>Resources/ConflictsTexts*.resx</c>, UI-008).</summary>
public sealed class ConflictsTexts;

/// <summary>
/// Conflictos de la instalación para la web (UI-053, SYNC-030 a SYNC-036): la lista de todos los repositorios, un
/// conflicto con la versión del repositorio con la que se abre (SYNC-035) y su resolución con el mismo núcleo que el
/// resto de canales, que valida el resultado como la operación original (SYNC-034).
/// </summary>
internal sealed class ConflictDesk(VaultInstallation installation)
{
    /// <summary>Conflictos de todos los repositorios disponibles, los más recientes primero; con
    /// <paramref name="includeResolved"/>, también los resueltos (SYNC-036: lo descartado sigue consultable).</summary>
    public IReadOnlyList<ConflictSummary> List(bool includeResolved)
    {
        var rows = new List<ConflictSummary>();
        foreach (var repository in installation.Repositories)
        {
            if (repository.Writer is not { } writer)
            {
                continue;
            }
            foreach (var id in writer.ListConflicts(!includeResolved))
            {
                if (writer.ReadConflict(id) is { } conflict)
                {
                    rows.Add(new(repository.Id, conflict));
                }
            }
        }
        return rows.OrderByDescending(row => row.Conflict.Created).ToArray();
    }

    /// <summary>Un conflicto con su versión actual leída en la revisión con la que se abre, que acompaña a la
    /// resolución (SYNC-035); <c>null</c> si el repositorio no está disponible o el conflicto no existe.</summary>
    public async Task<OpenedConflict?> OpenAsync(string repositoryId, string id, CancellationToken cancellationToken)
    {
        var writer = installation.Repositories.FirstOrDefault(repository => repository.Id == repositoryId)?.Writer;
        return writer is not null && await writer.OpenConflictAsync(id, cancellationToken) is { } opened
            ? new(repositoryId, opened.Conflict, opened.Revision)
            : null;
    }

    public Task<VaultSyncWriteResult> ResolveAsync(string repositoryId, string id, string openedAt,
        IReadOnlyList<VaultSyncChoice> choices, bool confirmDiscard, CancellationToken cancellationToken) =>
        installation.ResolveAsync(repositoryId, id, openedAt, choices, confirmDiscard, cancellationToken);

    /// <summary>Si el fichero es una fuente de <c>raw/</c>: se elige una versión, no se combina (SYNC-034).</summary>
    public static bool IsRaw(string path) => VaultSyncGit.Raw(path) is not null;

    /// <summary>Texto de una versión si es UTF-8 válido y sin caracteres nulos; <c>null</c> si es binaria, falta o no
    /// está disponible.</summary>
    public static string? Text(VaultSyncVersion? version)
    {
        if (version?.Content is not { } bytes || bytes.AsSpan().Contains((byte)0))
        {
            return null;
        }
        try
        {
            return new UTF8Encoding(false, true).GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return null;
        }
    }

    /// <summary>Si un fichero que ha chocado admite una combinación editada: los dos lados existen, son texto y no es
    /// una fuente de <c>raw/</c>.</summary>
    public static bool CanCombine(VaultSyncConflictFile file) =>
        !IsRaw(file.Path) && Text(file.Current) is not null && Text(file.Incoming) is not null;
}

/// <summary>Un conflicto en la lista, con su repositorio.</summary>
internal sealed record ConflictSummary(string Repository, VaultSyncConflict Conflict);

/// <summary>Un conflicto abierto en la web con la versión del repositorio con la que se abrió (SYNC-035).</summary>
internal sealed record OpenedConflict(string Repository, VaultSyncConflict Conflict, string OpenedAt);

/// <summary>Textos derivados de un conflicto que comparten la lista y la vista.</summary>
internal static class ConflictTexts
{
    /// <summary>Primera línea del mensaje de la operación (<c>page(vault): slug</c>, SYNC-037).</summary>
    public static string Summary(VaultSyncConflict conflict) =>
        conflict.Message.Split('\n', 2)[0].Trim() is { Length: > 0 } line ? line : conflict.Id;

    public static IEnumerable<string> Colliding(VaultSyncConflict conflict) =>
        conflict.Files.Where(file => file.Collides).Select(file => file.Path);

    public static string Origin(Microsoft.Extensions.Localization.IStringLocalizer<ConflictsTexts> text,
        VaultSyncConflictOrigin origin) => text["Origin_" + origin].Value;

    public static string Actor(Microsoft.Extensions.Localization.IStringLocalizer<ConflictsTexts> text,
        VaultSyncConflict conflict) => conflict.Actor switch
    {
        VaultSyncActor.Agent => string.Format(text["Actor_Agent"].Value, conflict.Token),
        VaultSyncActor.System => text["Actor_System"].Value,
        _ => text["Actor_Owner"].Value
    };
}

/// <summary>Lo elegido para un fichero que ha chocado (SYNC-034). Se conserva entre intentos: un resultado no válido o
/// una versión superada no lo pierden (SYNC-035).</summary>
public sealed class ConflictFileChoice
{
    public VaultSyncChoiceKind? Kind { get; set; }

    /// <summary>Texto que calcula la combinación a tres vías con los bloques elegidos.</summary>
    public string Merged { get; set; } = "";

    /// <summary>Si la combinación tiene todos sus bloques en conflicto elegidos.</summary>
    public bool MergeResolved { get; set; }

    /// <summary>Si el propietario retoca el resultado a mano; entonces manda <see cref="Edited"/>.</summary>
    public bool Manual { get; set; }

    public string Edited { get; set; } = "";

    /// <summary>Si la elección está completa: una versión, o una combinación terminada.</summary>
    public bool Complete => Kind switch
    {
        VaultSyncChoiceKind.Incoming or VaultSyncChoiceKind.Current => true,
        VaultSyncChoiceKind.Edited => Manual || MergeResolved,
        _ => false
    };

    public VaultSyncChoice ToChoice(string path) => Kind == VaultSyncChoiceKind.Edited
        ? new(path, VaultSyncChoiceKind.Edited, new UTF8Encoding(false).GetBytes(Manual ? Edited : Merged))
        : new(path, Kind ?? throw new InvalidOperationException("Falta la elección."));
}
