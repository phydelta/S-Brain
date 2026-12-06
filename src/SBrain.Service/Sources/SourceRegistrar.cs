using System.Text;
using SBrain.Vault;

namespace SBrain.Service;

public enum SourceOutcomeKind { Registered, Duplicate, TooLarge, Rejected, Unavailable }

/// <summary>Resultado de registrar una fuente desde la web (UI-045, UI-046).</summary>
/// <param name="Source">La fuente registrada, si se registró.</param>
/// <param name="ExistingCiteKey">Con <see cref="SourceOutcomeKind.Duplicate"/>, la fuente que ya tiene ese contenido
/// (BIN-012).</param>
/// <param name="Errors">Motivos del rechazo, con el código del núcleo.</param>
public sealed record SourceOutcome(SourceOutcomeKind Kind, RegisteredSource? Source = null, string? ExistingCiteKey = null,
    IReadOnlyList<SourceDiagnostic>? Errors = null, bool Published = false);

/// <summary>
/// Registra fuentes desde la web con el mismo núcleo que <c>ops/register_source</c> (<see cref="SourceIntake"/> y
/// <see cref="VaultInstallation.RegisterSourceAsync"/>): mismas validaciones, mismo límite de tamaño y mismo
/// almacenamiento en Git LFS. El propietario figura como autor del cambio.
/// </summary>
internal sealed class SourceRegistrar(VaultInstallation installation, InstallationOptions options)
{
    public const string Author = "owner";

    public long MaxFileBytes => options.RawFileBytes;
    public long MaxInlineBytes => options.SourceInlineBytes;

    /// <param name="originalName">Nombre del fichero, del que el núcleo toma la extensión.</param>
    /// <param name="citeKey">Nombre (<c>cite_key</c>) elegido; <c>null</c> para el derivado de
    /// <paramref name="originalName"/> (ING-002).</param>
    public async Task<SourceOutcome> RegisterAsync(string vault, string originalName, Stream content, string? folder,
        string? citeKey, string? note, CancellationToken cancellationToken)
    {
        var cleanNote = string.IsNullOrWhiteSpace(note) ? null : note;
        if (!SourceIntake.ArgumentsValid(originalName, cleanNote))
        {
            return new(SourceOutcomeKind.Rejected, Errors:
                [new("invalid-arguments", originalName, "El nombre o la nota no son válidos.")]);
        }
        var candidates = SourceIntake.Candidates(installation, vault);
        if (candidates.Length != 1 || candidates[0].Repository.Writer is null)
        {
            return new(SourceOutcomeKind.Unavailable);
        }
        var (repository, discovered) = candidates[0];
        SourceRegistrationResult result;
        try
        {
            result = await installation.RegisterSourceAsync(repository.Id, discovered,
                new SourceRegistration(originalName, content, string.IsNullOrWhiteSpace(folder) ? null : folder.Trim('/'),
                    string.IsNullOrWhiteSpace(citeKey) ? null : citeKey, cleanNote, Author),
                null, options.RawFileBytes, cancellationToken);
        }
        catch (Exception error) when (error is ArgumentException or IOException or InvalidOperationException)
        {
            return new(SourceOutcomeKind.Rejected, Errors: [new("rejected", originalName, error.Message)]);
        }
        if (result.Source is { } source && result.Commit is not null)
        {
            return new(SourceOutcomeKind.Registered, source, Published: result.Published);
        }
        if (result.Errors.FirstOrDefault(error => error.Code == "duplicate-source-content") is { } duplicate)
        {
            return new(SourceOutcomeKind.Duplicate, ExistingCiteKey: duplicate.ExistingCiteKey, Errors: result.Errors);
        }
        return result.Errors.Any(error => error.Code is "source-too-large" or "too-large")
            ? new(SourceOutcomeKind.TooLarge, Errors: result.Errors)
            : new(SourceOutcomeKind.Rejected, Errors: result.Errors);
    }

    /// <summary>Registra texto pegado (UI-046): el mismo límite que <c>content_text</c> de la API.</summary>
    public Task<SourceOutcome> RegisterTextAsync(string vault, string originalName, string text, string? folder,
        string? citeKey, string? note, CancellationToken cancellationToken)
    {
        if (!SourceIntake.InlineFits(text, options))
        {
            return Task.FromResult(new SourceOutcome(SourceOutcomeKind.TooLarge));
        }
        return RegisterWithStreamAsync();

        async Task<SourceOutcome> RegisterWithStreamAsync()
        {
            await using var stream = new MemoryStream(Encoding.UTF8.GetBytes(text));
            return await RegisterAsync(vault, originalName, stream, folder, citeKey, note, cancellationToken);
        }
    }
}
