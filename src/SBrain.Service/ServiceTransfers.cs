using System.Collections.Concurrent;
using System.Security.Cryptography;
using Microsoft.AspNetCore.WebUtilities;

namespace SBrain.Service;

/// <summary>Subidas y descargas binarias de la API (API-008, API-009). Viven en el volumen de datos solo una hora y
/// pertenecen al token que las creó; un reinicio las descarta.</summary>
internal sealed class ServiceTransfers
{
    internal static readonly TimeSpan Lifetime = TimeSpan.FromHours(1);
    private readonly string _directory;
    private readonly TimeProvider _clock;
    private readonly ConcurrentDictionary<string, Upload> _uploads = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, Download> _downloads = new(StringComparer.Ordinal);

    public ServiceTransfers(InstallationOptions options, TimeProvider clock)
    {
        _clock = clock;
        _directory = Path.Combine(options.DataDirectory, "transfers");
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
        Directory.CreateDirectory(_directory);
    }

    /// <summary>Guarda el cuerpo sin decodificar; <c>null</c> si supera <paramref name="maxBytes"/>.</summary>
    internal async Task<UploadReceipt?> UploadAsync(string token, Stream body, long maxBytes,
        CancellationToken cancellationToken)
    {
        Purge();
        var id = NewId();
        var path = Path.Combine(_directory, id);
        long size = 0;
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        try
        {
            await using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920,
                             FileOptions.Asynchronous))
            {
                var buffer = new byte[81920];
                int read;
                while ((read = await body.ReadAsync(buffer, cancellationToken)) > 0)
                {
                    size += read;
                    if (size > maxBytes)
                    {
                        File.Delete(path);
                        return null;
                    }
                    hash.AppendData(buffer, 0, read);
                    await file.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                }
            }
        }
        catch
        {
            File.Delete(path);
            throw;
        }
        var sha256 = Convert.ToHexStringLower(hash.GetHashAndReset());
        _uploads[id] = new(token, path, size, sha256, _clock.GetUtcNow() + Lifetime);
        return new(id, size, sha256);
    }

    /// <summary>Consume una subida del mismo token: un <c>upload_id</c> sirve para una sola operación.</summary>
    internal ConsumedUpload? Take(string id, string token)
    {
        Purge();
        if (!_uploads.TryGetValue(id, out var upload) || upload.Token != token ||
            !_uploads.TryRemove(new(id, upload)))
        {
            return null;
        }
        return new(upload.Path, upload.Size);
    }

    internal string Offer(string token, string name, string mimeType, Func<Stream> open)
    {
        Purge();
        var id = NewId();
        _downloads[id] = new(token, name, mimeType, open, _clock.GetUtcNow() + Lifetime);
        return id;
    }

    internal Download? Find(string id, string token)
    {
        Purge();
        return _downloads.TryGetValue(id, out var download) && download.Token == token ? download : null;
    }

    private void Purge()
    {
        var now = _clock.GetUtcNow();
        foreach (var (id, upload) in _uploads)
        {
            if (upload.Expires <= now && _uploads.TryRemove(new(id, upload)))
            {
                File.Delete(upload.Path);
            }
        }
        foreach (var (id, download) in _downloads)
        {
            if (download.Expires <= now)
            {
                _downloads.TryRemove(new(id, download));
            }
        }
    }

    private static string NewId() => WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(24));

    private sealed record Upload(string Token, string Path, long Size, string Sha256, DateTimeOffset Expires);

    internal sealed record Download(string Token, string Name, string MimeType, Func<Stream> Open, DateTimeOffset Expires);
}

internal sealed record UploadReceipt(string UploadId, long Size, string Sha256);

/// <summary>Fichero de una subida ya consumida; al liberarlo se borra del volumen de datos.</summary>
internal sealed class ConsumedUpload(string path, long size) : IDisposable
{
    internal long Size { get; } = size;

    internal Stream Open() => new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);

    public void Dispose() => File.Delete(path);
}
