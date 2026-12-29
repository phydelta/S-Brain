using System.Globalization;
using System.Text.RegularExpressions;
using Bunit;
using Microsoft.AspNetCore.Http;
using Microsoft.JSInterop;
using Phydelta.Ph4Blazor;
using SBrain.Service;

namespace SBrain.Vault.Tests;

/// <summary>Tema «tinta y marcador» (#106; UI-073 a UI-076): paleta, contraste, colores fuera de los componentes y datos que
/// guarda el navegador.</summary>
[TestClass]
public sealed partial class WebThemeTests
{
    private static readonly string Service = Path.Combine(ReadingWorld.FindRoot(), "src", "SBrain.Service");

    /// <summary>Variables de cada tema, según las lee el navegador: el oscuro solo cambia las que declara.</summary>
    private static (Dictionary<string, string> Light, Dictionary<string, string> Dark) Palette()
    {
        var blocks = Block().Matches(Comment().Replace(File.ReadAllText(Path.Combine(Service, "wwwroot", "theme", "tinta.css")), ""));
        Assert.HasCount(2, blocks);
        var read = blocks.Select(block => Variable().Matches(block.Groups[1].Value)
            .ToDictionary(variable => variable.Groups[1].Value, variable => variable.Groups[2].Value.Trim(), StringComparer.Ordinal)).ToArray();
        return (read[0], read[1]);
    }

    private static double Contrast(string first, string second)
    {
        var (a, b) = (Luminance(first), Luminance(second));
        return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
    }

    private static double Luminance(string color)
    {
        double Channel(int start)
        {
            var value = int.Parse(color.AsSpan(start, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255.0;
            return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Channel(1) + 0.7152 * Channel(3) + 0.0722 * Channel(5);
    }

    [TestMethod]
    [Description("Issue #106, UI-073: sin elegir, manda el sistema operativo, con la paleta y la tipografía propias")]
    public void Ui073_ElTemaInicialEsElDelSistema()
    {
        var options = new Ph4BlazorOptions();
        WebTheme.Configure(options);

        Assert.AreEqual(ColorScheme.Auto, options.DefaultTheme.ColorScheme);
        Assert.AreEqual(options.Palettes.Single().Name, options.DefaultTheme.Palette);
        Assert.AreEqual(options.Typographies.Single().Name, options.DefaultTheme.Typography);
        Assert.AreNotEqual(Ph4BlazorOptions.DefaultThemeStorageKey, options.ThemeStorageKey, "La 1.0 guardó en ella «sin paleta».");
        foreach (var variant in options.Palettes.Concat(options.Typographies))
        {
            Assert.IsTrue(File.Exists(Path.Combine(Service, "wwwroot", variant.Stylesheet!)), variant.Stylesheet);
        }
    }

    [TestMethod]
    [Description("Issue #106, UI-074: la paleta tiene los valores de la guía de estilo")]
    public void Ui074_LaPaletaCoincideConLaGuia()
    {
        var (light, dark) = Palette();
        var rows = GuideRow().Matches(File.ReadAllText(Path.Combine(ReadingWorld.FindRoot(), "docs", "estilo-web.md")));
        Assert.HasCount(18, rows);
        foreach (Match row in rows)
        {
            foreach (var name in GuideVariable().Matches(row.Groups[1].Value).Select(match => match.Groups[1].Value))
            {
                var variable = name.StartsWith("--bs-", StringComparison.Ordinal) ? "--p4b-theme-" + name["--bs-".Length..] : name;
                Assert.AreEqual(row.Groups[2].Value, light[variable], $"{name}, claro");
                Assert.AreEqual(row.Groups[3].Value, dark[variable], $"{name}, oscuro");
            }
        }
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    [Description("Issue #106, UI-075: el texto llega a 4,5:1 y los bordes y el foco, a 3:1")]
    public void Ui075_Contrastes(bool isDark)
    {
        var palette = isDark ? Palette().Dark : Palette().Light;
        string Theme(string name) => palette["--p4b-theme-" + name];
        void AtLeast(double minimum, string name, string first, string second) =>
            Assert.IsGreaterThanOrEqualTo(minimum, Contrast(first, second), $"{name}: {first} sobre {second}");

        foreach (var background in new[] { "body-bg", "tertiary-bg", "secondary-bg" })
        {
            foreach (var text in new[] { "body-color", "emphasis-color", "secondary-color", "tertiary-color", "link-color", "link-hover-color", "code-color",
                         "primary", "danger", "warning", "success", "info", "danger-text-emphasis", "warning-text-emphasis", "success-text-emphasis" })
            {
                AtLeast(4.5, $"{text} / {background}", Theme(text), Theme(background));
            }
            // Borde de los campos y contorno del foco.
            AtLeast(3, "borde", Theme("secondary-color"), Theme(background));
            AtLeast(3, "foco", Theme("focus-border-color"), Theme(background));
        }
        foreach (var role in new[] { "primary", "secondary", "success", "info", "warning", "danger", "light", "dark" })
        {
            AtLeast(4.5, role + " suave", Theme(role + "-text-emphasis"), Theme(role + "-bg-subtle"));
            foreach (var state in new[] { "", "-hover", "-active" })
            {
                AtLeast(4.5, role + state, Theme(role + "-contrast"), Theme(role + state));
            }
        }
        AtLeast(3, "interruptor apagado", "#" + Regex.Match(palette["--sb-switch-off-image"], "%23([0-9a-f]{6})").Groups[1].Value, Theme("body-bg"));
        AtLeast(4.5, "marcador", palette["--sb-on-mark"], palette["--sb-mark"]);
        AtLeast(4.5, "portada", palette["--sb-on-cover"], palette["--sb-cover"]);
        AtLeast(4.5, "portada suave", palette["--sb-cover-soft"], palette["--sb-cover"]);
        AtLeast(3, "foco en la portada", palette["--sb-mark"], palette["--sb-cover"]);
    }

    [TestMethod]
    [Description("Issue #106, UI-074: solo la paleta escribe colores")]
    public void Ui074_NingunComponenteEscribeUnColor()
    {
        foreach (var control in new[] { "color: #fff;", "color:#fff}", "color: #fff !important", "border: #ccc solid 1px", "rgb(0, 0, 0)", "color: white;", "border: 1px solid red;" })
        {
            Assert.IsTrue(LiteralColor().IsMatch(control), $"Control positivo: {control}");
        }
        var files = Directory.EnumerateFiles(Path.Combine(Service, "Components"), "*", SearchOption.AllDirectories)
            .Concat(Directory.EnumerateFiles(Path.Combine(Service, "Reading"), "*.cs"))
            .Append(Path.Combine(Service, "wwwroot", "sbrain.css")).ToArray();
        Assert.IsGreaterThan(50, files.Length);
        foreach (var file in files)
        {
            var found = LiteralColor().Match(File.ReadAllText(file));
            Assert.IsFalse(found.Success, $"{Path.GetFileName(file)}: {found.Value}");
        }
    }

    [TestMethod]
    [Description("Issue #106, UI-076: ida y vuelta, sin repetidas, con las últimas de cada vault")]
    public void Ui076_GuardaLasUltimasPaginasDeCadaVault()
    {
        RecentPage[] pages = [new("a", "uno"), new("b", "ñandú; x"), new("a", "dos"), new("a", "uno"), new("a", "tres"), new("a", "cuatro"), new("a", "cinco")];
        var value = RecentPages.Serialize(pages);

        Assert.IsFalse(value.Any(character => character is ';' or ',' or ' ' or '"'), "Son caracteres que cortan una cookie.");
        CollectionAssert.AreEqual(new RecentPage[] { new("a", "uno"), new("b", "ñandú; x"), new("a", "dos"), new("a", "tres"), new("a", "cuatro") },
            RecentPages.Parse($"otra=1; {RecentPages.CookieName}={value}; {WebTheme.StorageKey}=x").ToArray());
    }

    [TestMethod]
    [Description("Issue #106, UI-076: si no caben en la cookie, salen las más antiguas")]
    public void Ui076_DescartaLasMasAntiguasSiNoCaben()
    {
        var pages = Enumerable.Range(0, 60).Select(index => new RecentPage($"vault-{index}", new string('p', 100))).ToArray();
        var value = RecentPages.Serialize(pages);
        var kept = RecentPages.Parse($"{RecentPages.CookieName}={value}");

        Assert.IsLessThanOrEqualTo(RecentPages.MaxLength, value.Length);
        Assert.IsGreaterThan(5, kept.Count);
        CollectionAssert.AreEqual(pages.Take(kept.Count).ToArray(), kept.ToArray());
    }

    [TestMethod]
    [DataRow(null)]
    [DataRow("")]
    [DataRow("sbrain-recent=")]
    [DataRow("sbrain-recent=%5B%5B")]
    [DataRow("sbrain-recent=%7B%7D")]
    [DataRow("sbrain-recent=null")]
    [DataRow("sbrain-recent=[null,[],[\"a\"],[\"a\",null],[\"\",\"b\"]]")]
    [DataRow("xsbrain-recent=[[\"a\",\"b\"]]")]
    [Description("Issue #106, UI-076: un valor dañado equivale a no tener páginas")]
    public void Ui076_UnValorDanadoNoFalla(string? cookies) => Assert.IsEmpty(RecentPages.Parse(cookies));

    [TestMethod]
    [Description("Issue #106, UI-076: añadir parte de lo que hay en el navegador y pone la página la primera")]
    public async Task Ui076_AnadirPoneLaPaginaLaPrimera()
    {
        var browser = new Browser($"{RecentPages.CookieName}={RecentPages.Serialize([new("a", "uno"), new("a", "dos")])}");
        var recent = new RecentPages(browser);

        await recent.AddAsync(new("a", "dos"), secure: true);

        CollectionAssert.AreEqual(new RecentPage[] { new("a", "dos"), new("a", "uno") }, (await recent.ReadAsync()).ToArray());
        Assert.EndsWith("; path=/; max-age=31536000; samesite=strict; secure", browser.Cookie);
        browser.Closed = true;
        await recent.AddAsync(new("a", "tres"), secure: true);
        Assert.IsEmpty(await recent.ReadAsync());
    }

    /// <summary>Navegador con una sola cookie, o cerrado.</summary>
    private sealed class Browser(string cookie) : IJSRuntime
    {
        public string Cookie { get; private set; } = cookie;
        public bool Closed { get; set; }

        public ValueTask<TValue> GetValueAsync<TValue>(string identifier)
        {
            Check(identifier);
            return ValueTask.FromResult((TValue)(object)Cookie);
        }

        public ValueTask SetValueAsync<TValue>(string identifier, TValue value)
        {
            Check(identifier);
            Cookie = (string)(object)value!;
            return ValueTask.CompletedTask;
        }

        private void Check(string identifier)
        {
            Assert.AreEqual("document.cookie", identifier);
            if (Closed)
            {
                throw new JSDisconnectedException("cerrado");
            }
        }

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) => throw new NotSupportedException();
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) => throw new NotSupportedException();
    }

    [GeneratedRegex(@"/\*.*?\*/", RegexOptions.Singleline)] private static partial Regex Comment();
    [GeneratedRegex(@"\{([^}]*)\}")] private static partial Regex Block();
    [GeneratedRegex(@"^\s*(--[\w-]+):\s*(.*);\s*$", RegexOptions.Multiline)] private static partial Regex Variable();
    [GeneratedRegex(@"^\|[^|]*\|([^|]*)\| `(#[0-9a-f]{6})` \| `(#[0-9a-f]{6})` \|", RegexOptions.Multiline)] private static partial Regex GuideRow();
    [GeneratedRegex(@"`(--[\w-]+)`")] private static partial Regex GuideVariable();
    [GeneratedRegex(@"(?<=[:,\s(""'])#(?=[0-9a-fA-F]*[a-fA-F]|0{3}|0{6})(?:[0-9a-fA-F]{8}|[0-9a-fA-F]{6}|[0-9a-fA-F]{3,4})\b(?![\w-])|\b(?:rgba?|hsla?)\(\s*\d|(?:color|background|border[\w-]*|fill|stroke|outline)\s*:[^;}\r\n]*\b(?:white|black|red|green|blue|yellow|orange|gray|grey)\b")] private static partial Regex LiteralColor();
}
