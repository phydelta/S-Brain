using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace SBrain.Vault;

internal sealed class SourceGit(string repositoryPath)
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

    internal void Run(string[] arguments, byte[]? input = null, Action<Stream>? output = null)
    {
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
        info.Environment.Remove("GIT_LFS_SKIP_SMUDGE");
        info.Environment.Remove("GIT_LFS_SKIP_DOWNLOAD_ERRORS");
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

        var stderr = process.StandardError.ReadToEndAsync();
        var stdin = WriteInput(process, input);
        try
        {
            var stdout = process.StandardOutput.BaseStream;
            (output ?? (stream => stream.CopyTo(Stream.Null)))(stdout);
            process.WaitForExit();
            if (process.ExitCode != 0)
            {
                throw new SourceGitException(arguments[0], process.ExitCode, stderr.GetAwaiter().GetResult().Trim());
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

    private static async Task WriteInput(Process process, byte[]? input)
    {
        await using var stream = process.StandardInput.BaseStream;
        if (input is not null)
        {
            await stream.WriteAsync(input).ConfigureAwait(false);
        }
    }
}

internal sealed class SourceGitException(string operation, int exitCode, string detail)
    : IOException($"Git ({operation}) terminó con código {exitCode}: {detail}")
{
    internal int ExitCode { get; } = exitCode;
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
