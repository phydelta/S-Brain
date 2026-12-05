using System.Diagnostics;
using System.Text;
using SBrain.Vault;

namespace SBrain.Vault.Tests;

internal sealed class DerivedFixture : IDisposable
{
    private readonly string _temporary = Directory.CreateTempSubdirectory("sbrain-derivados-").FullName;

    internal string Repo => Path.Combine(_temporary, "repositorio");
    internal string State => Path.Combine(_temporary, "estado");

    internal DerivedFixture()
    {
        Directory.CreateDirectory(Repo);
        Git("init", "--quiet");
        Git("config", "user.name", "Pruebas S-Brain");
        Git("config", "user.email", "pruebas@example.invalid");
        Git("config", "commit.gpgsign", "false");
        Git("config", "core.autocrlf", "false");
        Git("config", "core.hooksPath", Path.Combine(_temporary, "sin-hooks"));
        Git("lfs", "install", "--local", "--skip-smudge");
    }

    internal DiscoveredVault CreateVault(string name, string language) => new VaultRepository(Repo).Create(name, language).Vault;

    internal string Commit()
    {
        Git("add", "-A");
        Git("commit", "--quiet", "--allow-empty", "-m", "Cambios de prueba");
        return Git("rev-parse", "HEAD").Trim();
    }

    internal static string Note(string title, string body, string fields = "", string type = "concept") =>
        $"---\ntype: {type}\ntitle: {title}\n{fields}---\n{body}\n";

    internal void Write(string path, string content) => File.WriteAllText(Prepare(path), content, new UTF8Encoding(false));

    internal void Write(string path, byte[] content) => File.WriteAllBytes(Prepare(path), content);

    internal string Prepare(string path)
    {
        var absolute = Path.Combine(Repo, path.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(absolute)!);
        return absolute;
    }

    internal string Git(params string[] arguments)
    {
        var start = new ProcessStartInfo("git")
        {
            WorkingDirectory = Repo,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false
        };
        start.Environment["GIT_TERMINAL_PROMPT"] = "0";
        start.Environment["GIT_LFS_SKIP_SMUDGE"] = "1";
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }
        using var process = Process.Start(start) ?? throw new InvalidOperationException("No se inició git.");
        var stderr = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Assert.AreEqual(0, process.ExitCode, stderr.GetAwaiter().GetResult());
        return output;
    }

    public void Dispose()
    {
        var directory = new DirectoryInfo(_temporary);
        if (OperatingSystem.IsWindows())
        {
            foreach (var file in directory.EnumerateFiles("*", SearchOption.AllDirectories))
            {
                file.IsReadOnly = false;
            }
        }
        directory.Delete(recursive: true);
    }
}
