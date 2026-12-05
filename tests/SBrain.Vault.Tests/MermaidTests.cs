using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using SBrain.Vault;

namespace SBrain.Vault.Tests;

[TestClass]
public sealed class MermaidTests
{
    private const string Concept = "---\ntype: concept\ntitle: Redes\n---\n";
    private const string Diagram = "---\ntype: diagram\ntitle: Redes\nengine: mermaid\n---\n";
    private const string Valid = "flowchart TD\nA --> B";
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("sbrain-mermaid-");

    [TestCleanup]
    public void Clean() => _root.Delete(recursive: true);

    [TestMethod]
    public void Inspect_CommonMarkBlocksUseRealTypesAndAccessibleText()
    {
        using var validator = new NodeMermaidValidator(EngineDirectory());
        var (pages, path) = Page("uno", validator);
        var markdown = Concept + """
            La *ruta* pasa por `B`.

            > ~~~~mermaid argumentos
            > flowchart TD
            > accTitle: Título del bloque
            > accDescr {
            >   Una descripción
            > }
            > A --> B
            > ~~~~

            ```mermaid
            sequenceDiagram
            A->>B: Saludo
            ```

            ```Mermaid
            ignorado
            ```

                ```mermaid
                ignorado
                ```
            """;
        File.WriteAllText(path, markdown);

        var result = pages.Inspect();
        var page = result.Pages.Single();
        Assert.IsEmpty(result.Diagnostics);
        Assert.AreEqual(markdown, page.Markdown);
        Assert.HasCount(2, page.MermaidBlocks);
        var flow = page.MermaidBlocks[0];
        var sequence = page.MermaidBlocks[1];
        Assert.AreEqual((7, 3, "flowchart-v2"), (flow.Line, flow.Column, flow.Validation.DiagramType));
        Assert.AreEqual("Título del bloque", flow.AccessibleTitle);
        Assert.AreEqual("Una descripción", flow.AccessibleDescription.Trim());
        Assert.AreEqual("sequence", sequence.Validation.DiagramType);
        Assert.AreEqual("sequenceDiagram\nA->>B: Saludo", sequence.Source);
        Assert.AreEqual("Redes", sequence.AccessibleTitle);
        Assert.AreEqual("La ruta pasa por B.", sequence.AccessibleDescription);
        Assert.IsNotNull(pages.PrepareUpdate("wiki/redes.md", markdown, PageAuthor.Owner).Write);
    }

    [TestMethod]
    public void PrepareAndInspect_InvalidBlocksIncludePathStartAndParserErrors()
    {
        using var validator = new NodeMermaidValidator(EngineDirectory());
        var (pages, path) = Page("uno", validator);
        var markdown = (Concept + Block("flowchart TD\nA -->") + "\n" + Block("sequenceDiagram\nA->>"))
            .Replace("\n", "\r\n", StringComparison.Ordinal);
        File.WriteAllText(path, markdown);

        var write = pages.PrepareCreate("wiki", markdown, PageAuthor.Owner, "nueva");
        Assert.IsNull(write.Write);
        var read = pages.Inspect();
        Assert.AreEqual(markdown, read.Pages.Single().Markdown);
        Assert.IsTrue(read.Pages.Single().MermaidBlocks.All(block => block.Validation.Status == MermaidValidationStatus.Invalid));
        foreach (var (diagnostics, expectedPath) in new[]
                 { (write.Diagnostics, "wiki/nueva.md"), (read.Diagnostics, "wiki/redes.md") })
        {
            CollectionAssert.AreEqual(new int?[] { 5, 10 }, diagnostics.Select(item => item.Line).ToArray());
            foreach (var item in diagnostics)
            {
                Assert.AreEqual(expectedPath, item.PagePath);
                Assert.AreEqual(1, item.Column);
                Assert.AreEqual("mermaid-invalid", item.Code);
                Assert.Contains("Parse error", item.Message);
            }
        }
    }

    [TestMethod]
    public void Prepare_DiagramRequiresBlockButMissingDescriptionOnlyWarns()
    {
        using var validator = new NodeMermaidValidator(EngineDirectory());
        var (pages, path) = Page("uno", validator);
        const string noBlock = Diagram + "Descripción.\n";
        var missing = pages.PrepareCreate("wiki", noBlock, PageAuthor.Owner);
        Assert.IsNull(missing.Write);
        Assert.AreEqual("diagram-without-block", missing.Diagnostics.Single().Code);
        File.WriteAllText(path, noBlock);
        Assert.AreEqual("diagram-without-block", pages.Inspect().Diagnostics.Single().Code);

        var noDescription = pages.PrepareCreate("wiki", Diagram + "# Encabezado\n\n" + Block(Valid),
            PageAuthor.Owner, "otra");
        Assert.IsNotNull(noDescription.Write, string.Join("; ", noDescription.Diagnostics));
        var warning = noDescription.Diagnostics.Single();
        Assert.AreEqual(("diagram-without-description", PageDiagnosticSeverity.Warning), (warning.Code, warning.Severity));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void PrepareAndInspect_MissingWorkerDoesNotClassifyAsInvalidOrBlockPlainPages(bool configured)
    {
        using var validator = configured
            ? new NodeMermaidValidator(EngineDirectory(), nodeExecutable: Path.Combine(_root.FullName, "missing-node"))
            : null;
        var (pages, path) = Page("uno", validator);
        var markdown = Concept + Block(Valid);
        File.WriteAllText(path, markdown);

        Assert.IsNotNull(pages.PrepareCreate("wiki", Concept, PageAuthor.Owner, "otra").Write);
        var write = pages.PrepareUpdate("wiki/redes.md", markdown, PageAuthor.Owner);
        Assert.IsNull(write.Write);
        Assert.AreEqual("validator-unavailable", write.Diagnostics.Single().Code);
        var read = pages.Inspect();
        Assert.AreEqual(MermaidValidationStatus.Unavailable, read.Pages.Single().MermaidBlocks.Single().Validation.Status);
        var warning = read.Diagnostics.Single();
        Assert.AreEqual(("check-failed", PageDiagnosticSeverity.Warning, 5), (warning.Code, warning.Severity, warning.Line));
    }

    [TestMethod]
    public void Validate_DefaultLimitAcceptsExactlyFiftyThousandAndRejectsNextCharacter()
    {
        using var validator = new NodeMermaidValidator(EngineDirectory());
        var source = (Valid + "\n%%").PadRight(50_000, 'x');
        Assert.AreEqual(MermaidValidationStatus.Valid, validator.Validate(source[..^1]).Status);
        Assert.AreEqual(MermaidValidationStatus.Valid, validator.Validate(source).Status);
        var failure = validator.Validate(source + "x");
        Assert.AreEqual(MermaidValidationStatus.TooLarge, failure.Status);
        Assert.Contains("50000", failure.Message!);
    }

    [TestMethod]
    public void Validate_UnresponsiveProcessIsKilledAndNextRequestStartsAnother()
    {
        WorkerFixture(MermaidEngine.Version);
        using var validator = new NodeMermaidValidator(_root.FullName, timeout: TimeSpan.FromSeconds(2));
        var first = validator.Validate("pid");
        Assert.AreEqual(MermaidValidationStatus.Valid, first.Status, first.Message);
        using var previous = Process.GetProcessById(int.Parse(first.DiagramType!, CultureInfo.InvariantCulture));

        var watch = Stopwatch.StartNew();
        var timeout = validator.Validate("bloqueado");
        Assert.AreEqual(MermaidValidationStatus.TimedOut, timeout.Status);
        Assert.IsLessThan(TimeSpan.FromSeconds(5), watch.Elapsed);
        Assert.IsTrue(previous.WaitForExit(2_000), "El proceso bloqueado debe terminar.");
        var next = validator.Validate("pid");
        Assert.AreEqual(MermaidValidationStatus.Valid, next.Status, next.Message);
        Assert.AreNotEqual(first.DiagramType, next.DiagramType);
    }

    [TestMethod]
    public void Validate_RejectsWorkerWithDifferentVersionBeforeTrustingItsResponses()
    {
        WorkerFixture("0.0.0");
        using var validator = new NodeMermaidValidator(_root.FullName);
        var result = validator.Validate(Valid);
        Assert.AreEqual(MermaidValidationStatus.Unavailable, result.Status);
        Assert.Contains(MermaidEngine.Version, result.Message!);
        Assert.Contains("0.0.0", result.Message!);
    }

    [TestMethod]
    public void InspectAfterUpgrade_RechecksAllVaultsWithoutRewritingTheirPages()
    {
        using var validator = new NodeMermaidValidator(EngineDirectory());
        var (first, firstPath) = Page("uno", validator);
        var (second, secondPath) = Page("dos", validator);
        var valid = Concept + Block(Valid);
        var invalid = Concept + Block("flowchart TD\nA -->");
        File.WriteAllText(firstPath, valid);
        File.WriteAllText(secondPath, invalid);

        var checkedVaults = MermaidEngine.InspectAfterUpgrade("0.0.0", [first, second]);
        Assert.HasCount(2, checkedVaults);
        Assert.AreEqual("flowchart-v2", checkedVaults[0].Pages.Single().MermaidBlocks.Single().Validation.DiagramType);
        Assert.AreEqual("mermaid-invalid", checkedVaults[1].Diagnostics.Single().Code);
        Assert.AreEqual(valid, File.ReadAllText(firstPath));
        Assert.AreEqual(invalid, File.ReadAllText(secondPath));
        Assert.IsEmpty(MermaidEngine.InspectAfterUpgrade(MermaidEngine.Version, [first, second]));
    }

    internal static string EngineDirectory()
    {
        for (var current = new DirectoryInfo(AppContext.BaseDirectory); current is not null; current = current.Parent)
        {
            var engine = Path.Combine(current.FullName, "src", "SBrain.Vault", "Diagrams", "Engine");
            if (File.Exists(Path.Combine(engine, "validator.mjs")))
            {
                return engine;
            }
        }

        throw new DirectoryNotFoundException("No se encuentra el auxiliar Mermaid del repositorio.");
    }

    private (VaultPages Pages, string Path) Page(string name, IMermaidValidator? validator)
    {
        var folder = _root.CreateSubdirectory(name);
        var wiki = folder.CreateSubdirectory("wiki");
        var vault = new DiscoveredVault(name, _root.FullName, folder.FullName, new VaultConfig(1, "es", null, null, null));
        return (new VaultPages(vault, (_, _) => false, otherVaults: null, validator), Path.Combine(wiki.FullName, "redes.md"));
    }

    private void WorkerFixture(string version) =>
        File.WriteAllText(Path.Combine(_root.FullName, "validator.mjs"), $$"""
            import { createInterface } from 'node:readline';
            console.log(JSON.stringify({ version: {{JsonSerializer.Serialize(version)}} }));
            for await (const line of createInterface({ input: process.stdin })) {
              if (JSON.parse(line) === 'bloqueado') {
                await new Promise(resolve => setInterval(() => {}, 100));
              }
              console.log(JSON.stringify({ diagramType: String(process.pid) }));
            }
            """);

    private static string Block(string source) => $"```mermaid\n{source}\n```\n";
}
