using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace SBrain.Vault;

internal sealed class SourceGit(string repositoryPath, string? indexPath = null, bool skipSmudge = false,
    VaultRemoteAccess? access = null)
{
    internal string Text(params string[] arguments) => Encoding.UTF8.GetString(Bytes(arguments));

    internal byte[] Bytes(string[] arguments)
    {
        using var buffer = new MemoryStream();
        Run(arguments, output: stream => stream.CopyTo(buffer));
        return buffer.ToArray();
    }

    internal string HashBlob(string oid)
    {
        string? hash = null;
        Run(["cat-file", "blob", oid], output: stream => hash = SourceHash.Compute(stream));
        return hash ?? throw new InvalidOperationException("Git no devolvió el objeto solicitado.");
    }

    /// <summary>Lee varios blobs con un único proceso y los entrega de uno en uno, en el orden pedido.</summary>
    /// <param name="blobs">Ruta, que identifica el blob en <paramref name="add"/> y en los errores, y nombre del objeto en Git:
    /// su identificador o <c>:ruta</c> para el índice.</param>
    /// <param name="add">Recibe la ruta y el contenido de cada blob.</param>
    /// <param name="cancellationToken">Cancela la lectura y termina el proceso.</param>
    internal void ReadBlobs(IReadOnlyCollection<(string Path, string Object)> blobs, Action<string, byte[]> add,
        CancellationToken cancellationToken = default)
    {
        if (blobs.Count == 0)
        {
            return;
        }

        if (blobs.FirstOrDefault(blob => blob.Object.Contains('\n', StringComparison.Ordinal)) is { Path: not null } invalid)
        {
            throw new IOException($"'{invalid.Path}' no se puede leer por lotes porque contiene un salto de línea.");
        }

        var complete = false;
        Run(["cat-file", "--batch"], Encoding.UTF8.GetBytes(string.Concat(blobs.Select(blob => blob.Object + "\n"))),
            output: stream =>
            {
                using var reader = new BinaryReader(new BufferedStream(stream), Encoding.ASCII, leaveOpen: true);
                try
                {
                    foreach (var blob in blobs)
                    {
                        add(blob.Path, ReadBlob(reader, blob.Path, blob.Object));
                    }

                    complete = true;
                }
                catch (EndOfStreamException)
                {
                    // Git terminó antes de tiempo: Run informa de la cancelación o de su código de salida.
                }
            }, cancellationToken: cancellationToken);
        if (!complete)
        {
            throw new IOException("Git no devolvió todos los objetos solicitados.");
        }
    }

    private static byte[] ReadBlob(BinaryReader reader, string path, string name)
    {
        var header = new StringBuilder();
        byte next;
        while ((next = reader.ReadByte()) != '\n' && header.Length < 128)
        {
            header.Append((char)next);
        }

        var metadata = header.ToString().Split(' ');
        if (metadata.Length != 3 || (name[0] != ':' && metadata[0] != name) || metadata[1] != "blob" ||
            !int.TryParse(metadata[2], NumberStyles.None, CultureInfo.InvariantCulture, out var size))
        {
            throw new IOException($"Git no devolvió el blob de '{path}'.");
        }

        var bytes = reader.ReadBytes(size);
        if (bytes.Length != size)
        {
            throw new EndOfStreamException();
        }

        return reader.ReadByte() == '\n' ? bytes : throw new IOException($"Git devolvió un blob incompleto para '{path}'.");
    }

    internal void Run(string[] arguments, byte[]? input = null, Action<Stream>? output = null,
        DateTimeOffset? committerDate = null, GitAuthor? author = null, bool systemCommitter = false,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var operation = 0;
        while (arguments[operation] == "-c")
        {
            operation += 2;
        }

        var remote = access ?? VaultRemoteAccess.For(repositoryPath);
        var lfs = arguments[operation] == "lfs" ? arguments[operation + 1] : null;
        // «lfs smudge» solo conecta si falta el objeto: con una credencial inutilizable debe seguir leyendo los locales.
        var problem = arguments[operation] is "clone" or "fetch" or "push" || lfs is "push" or "smudge" ? remote?.Problem() : null;
        if (problem is not null && lfs != "smudge")
        {
            throw new SourceGitException(problem);
        }

        var info = new ProcessStartInfo("git")
        {
            WorkingDirectory = repositoryPath,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardErrorEncoding = Encoding.UTF8,
            CreateNoWindow = true
        };
        info.Environment["GIT_TERMINAL_PROMPT"] = "0";
        info.Environment["GCM_INTERACTIVE"] = "never";
        // Mensajes sin traducir: el servicio reconoce en ellos el rechazo de una credencial (SEC-030).
        info.Environment["LANGUAGE"] = "en";
        if (skipSmudge)
        {
            info.Environment["GIT_LFS_SKIP_SMUDGE"] = "1";
        }
        else
        {
            info.Environment.Remove("GIT_LFS_SKIP_SMUDGE");
        }

        info.Environment.Remove("GIT_LFS_SKIP_DOWNLOAD_ERRORS");
        remote?.Apply(info.Environment, connect: problem is null);
        if (indexPath is not null)
        {
            info.Environment["GIT_INDEX_FILE"] = indexPath;
        }

        if (author is not null)
        {
            info.Environment["GIT_AUTHOR_NAME"] = author.Name;
            info.Environment["GIT_AUTHOR_EMAIL"] = author.Email;
            if (author.Date is { } authorDate)
            {
                info.Environment["GIT_AUTHOR_DATE"] = FormatDate(authorDate);
            }
        }

        if (systemCommitter)
        {
            info.Environment["GIT_COMMITTER_NAME"] = "S-Brain";
            info.Environment["GIT_COMMITTER_EMAIL"] = "system@s-brain.invalid";
        }

        if (committerDate is { } date)
        {
            info.Environment["GIT_COMMITTER_DATE"] = FormatDate(date);
        }

        info.ArgumentList.Add("--no-pager");
        info.ArgumentList.Add("--literal-pathspecs");
        foreach (var argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }

        using var process = new Process { StartInfo = info };
        try
        {
            process.Start();
        }
        catch (Win32Exception error)
        {
            throw new IOException("No se pudo ejecutar Git; compruebe la instalación.", error);
        }

        using var cancelled = cancellationToken.Register(() =>
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }
            }
            catch (InvalidOperationException) when (process.HasExited)
            {
                // Git terminó antes de que se pudiera interrumpir.
            }
        });
        var stderr = process.StandardError.ReadToEndAsync();
        var stdin = WriteInput(process, input);
        try
        {
            var stdout = process.StandardOutput.BaseStream;
            (output ?? (stream => stream.CopyTo(Stream.Null)))(stdout);
            process.WaitForExit();
            cancellationToken.ThrowIfCancellationRequested();
            if (process.ExitCode != 0)
            {
                if (problem is not null)
                {
                    throw new SourceGitException(problem);
                }

                var detail = stderr.GetAwaiter().GetResult().Trim();
                throw new SourceGitException(arguments[operation], process.ExitCode, remote?.Redact(detail) ?? detail);
            }

            stdin.GetAwaiter().GetResult();
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                process.WaitForExit();
            }
        }
    }

    private static string FormatDate(DateTimeOffset date) =>
        date.ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture);

    private static async Task WriteInput(Process process, byte[]? input)
    {
        await using var stream = process.StandardInput.BaseStream;
        if (input is not null)
        {
            await stream.WriteAsync(input).ConfigureAwait(false);
        }
    }
}

internal sealed record GitAuthor(string Name, string Email, DateTimeOffset? Date = null);

internal sealed class SourceGitException : IOException
{
    internal SourceGitException(string operation, int exitCode, string detail)
        : base($"Git ({operation}) terminó con código {exitCode}: {detail}") => ExitCode = exitCode;

    /// <summary>No se llegó a ejecutar Git.</summary>
    internal SourceGitException(string message) : base(message) => ExitCode = -1;

    internal int ExitCode { get; }
}

internal static class SourceHash
{
    internal static string Compute(Stream stream) => Convert.ToHexStringLower(SHA256.HashData(stream));
}

internal sealed partial record SourcePointer(string Hash, long Size)
{
    internal const int MaxLength = 1024;

    internal static SourcePointer? Parse(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length >= MaxLength)
        {
            return null;
        }

        var lines = Encoding.UTF8.GetString(bytes).Trim().Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length < 3 || lines[0] is not ("version https://git-lfs.github.com/spec/v1" or
            "version https://hawser.github.com/spec/v1" or "version http://git-media.io/v/2"))
        {
            return null;
        }

        var fields = lines.AsSpan(1, lines.Length - 2).ToArray().Where(line => !line.StartsWith("ext-", StringComparison.Ordinal)).ToArray();
        var oid = fields.Length == 1 ? OidLine().Match(fields[0]) : Match.Empty;
        if (!oid.Success || !lines[^1].StartsWith("size ", StringComparison.Ordinal) ||
            !long.TryParse(lines[^1].AsSpan(5), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var length) ||
            length < 0 || lines.Skip(1).SkipLast(1).Where(line => line.StartsWith("ext-", StringComparison.Ordinal))
                .Any(line => !ExtensionLine().IsMatch(line)))
        {
            return null;
        }

        return new SourcePointer(oid.Groups[1].Value, length);
    }

    [GeneratedRegex(@"\Aoid sha256:([a-f0-9]{64})\z", RegexOptions.CultureInvariant)]
    private static partial Regex OidLine();

    [GeneratedRegex(@"\Aext-[0-9]+-[A-Za-z0-9_].* sha256:[a-f0-9]{64}\z", RegexOptions.CultureInvariant)]
    private static partial Regex ExtensionLine();
}
