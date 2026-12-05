using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace SBrain.Vault;

/// <summary>Reutiliza un auxiliar local, con un plazo total por bloque y reinicio tras un fallo.</summary>
public sealed class NodeMermaidValidator : IMermaidValidator, IDisposable
{
    private static readonly JsonSerializerOptions Protocol = new(JsonSerializerDefaults.Web);
    private readonly SemaphoreSlim _gate = new(1);
    private readonly string _engineDirectory;
    private readonly string _nodeExecutable;
    private readonly int _maxCharacters;
    private readonly TimeSpan _timeout;
    private Process? _worker;
    private bool _disposed;

    public NodeMermaidValidator(string engineDirectory, int maxCharacters = MermaidEngine.DefaultMaxCharacters,
        TimeSpan? timeout = null, string nodeExecutable = "node")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(engineDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(nodeExecutable);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxCharacters);
        _timeout = timeout ?? MermaidEngine.DefaultTimeout;
        if (_timeout <= TimeSpan.Zero || _timeout.TotalMilliseconds > int.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(timeout));
        }

        _engineDirectory = Path.GetFullPath(engineDirectory);
        _nodeExecutable = nodeExecutable;
        _maxCharacters = maxCharacters;
    }

    public MermaidValidation Validate(string source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return source.Length > _maxCharacters
            ? new(MermaidValidationStatus.TooLarge,
                $"El bloque Mermaid supera el máximo de {_maxCharacters} caracteres.")
            : ValidateAsync(source).GetAwaiter().GetResult();
    }

    private async Task<MermaidValidation> ValidateAsync(string source)
    {
        using var deadline = new CancellationTokenSource(_timeout);
        var token = deadline.Token;
        var acquired = false;
        var sent = false;
        try
        {
            await _gate.WaitAsync(token).ConfigureAwait(false);
            acquired = true;
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_worker is null || _worker.HasExited)
            {
                StopWorker();
                _worker = StartWorker();
                var handshake = await ReadAsync(_worker, token).ConfigureAwait(false);
                if (handshake.Version != MermaidEngine.Version)
                {
                    StopWorker();
                    return Unavailable($"Se esperaba Mermaid {MermaidEngine.Version}, pero el auxiliar anunció " +
                        $"'{handshake.Version ?? "(sin versión)"}'.");
                }
            }

            token.ThrowIfCancellationRequested();
            sent = true;
            await _worker.StandardInput.WriteLineAsync(JsonSerializer.Serialize(source).AsMemory(), token).WaitAsync(token)
                .ConfigureAwait(false);
            await _worker.StandardInput.FlushAsync(token).WaitAsync(token).ConfigureAwait(false);
            var reply = await ReadAsync(_worker, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (reply.Error is { } error)
            {
                return new(MermaidValidationStatus.Invalid, error);
            }

            if (string.IsNullOrWhiteSpace(reply.DiagramType))
            {
                StopWorker();
                return Unavailable("El auxiliar devolvió una respuesta sin tipo de diagrama.");
            }

            return new(MermaidValidationStatus.Valid, DiagramType: reply.DiagramType,
                AccessibleTitle: reply.Title, AccessibleDescription: reply.Description);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            if (acquired)
            {
                StopWorker();
            }

            return sent || !acquired
                ? new(MermaidValidationStatus.TimedOut, "Se agotó el plazo para validar el bloque Mermaid.")
                : Unavailable("El auxiliar Mermaid no estuvo listo dentro del plazo.");
        }
        catch (Exception ex) when (ex is IOException or Win32Exception or JsonException)
        {
            if (acquired)
            {
                StopWorker();
            }

            return Unavailable($"El auxiliar Mermaid no pudo validar el bloque ({ex.GetType().Name}).");
        }
        finally
        {
            if (acquired)
            {
                _gate.Release();
            }
        }
    }

    private Process StartWorker()
    {
        var start = new ProcessStartInfo(_nodeExecutable)
        {
            WorkingDirectory = AppContext.BaseDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8
        };
        start.Environment.Remove("NODE_OPTIONS");
        start.Environment.Remove("NODE_PATH");
        start.ArgumentList.Add("--permission");
        start.ArgumentList.Add($"--allow-fs-read={_engineDirectory}");
        start.ArgumentList.Add(Path.Combine(_engineDirectory, "validator.mjs"));
        start.ArgumentList.Add(_maxCharacters.ToString(CultureInfo.InvariantCulture));
        var worker = Process.Start(start) ?? throw new IOException("No se pudo arrancar el auxiliar.");
        // El protocolo de errores va por stdout; no propagar posibles datos del vault desde stderr.
        worker.BeginErrorReadLine();
        return worker;
    }

    private static async Task<WorkerReply> ReadAsync(Process worker, CancellationToken token)
    {
        var line = await worker.StandardOutput.ReadLineAsync(token).AsTask().WaitAsync(token).ConfigureAwait(false);
        return line is null
            ? throw new IOException("El auxiliar cerró su salida.")
            : JsonSerializer.Deserialize<WorkerReply>(line, Protocol) ?? throw new JsonException("Respuesta vacía.");
    }

    private void StopWorker()
    {
        if (_worker is not { } worker)
        {
            return;
        }

        _worker = null;
        using (worker)
        {
            try
            {
                if (!worker.HasExited)
                {
                    worker.Kill();
                }
            }
            catch (InvalidOperationException) when (worker.HasExited)
            {
                // El proceso salió entre HasExited y Kill.
            }
        }
    }

    public void Dispose()
    {
        _gate.Wait();
        try
        {
            _disposed = true;
            StopWorker();
        }
        finally
        {
            _gate.Release();
        }
    }

    private static MermaidValidation Unavailable(string message) => new(MermaidValidationStatus.Unavailable, message);

    private sealed record WorkerReply(string? Version, string? Error, string? DiagramType, string? Title, string? Description);
}
