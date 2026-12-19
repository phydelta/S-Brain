using SBrain.Service;

namespace SBrain.Vault.Tests;

/// <summary>
/// Issue #44: resaltado del fragmento de los resultados (UI-026, SRCH-013) y rutas de la web de fuentes
/// (<see cref="ShellRoutes"/>). El resaltado trabaja sobre texto plano y nunca produce marcado (SEC-036).
/// </summary>
[TestClass]
public sealed class SearchHighlightTests
{
    private static string[] Marcados(IReadOnlyList<SnippetPart> partes) =>
        [.. partes.Where(parte => parte.Match).Select(parte => parte.Text)];

    private static string Unido(IReadOnlyList<SnippetPart> partes) => string.Concat(partes.Select(parte => parte.Text));

    [TestMethod]
    [Description("Issue #44, UI-026, SRCH-013: los trozos reconstruyen el fragmento original sin perder ni duplicar texto")]
    public void Srch013_LosTrozosReconstruyenElFragmentoOriginal()
    {
        const string fragmento = "El tomate se trasplanta en mayo; el Tomate maduro se cosecha en julio.";
        var partes = SearchHighlight.Split(fragmento, "tomate");

        Assert.AreEqual(fragmento, Unido(partes));
        CollectionAssert.AreEqual(new[] { "tomate", "Tomate" }, Marcados(partes), "Solo se marcan los términos buscados.");
    }

    [TestMethod]
    [Description("Issue #44, SRCH-013: mayúsculas y minúsculas se resaltan por igual y se conserva el texto original")]
    public void Srch013_LasMayusculasNoImpidenElResaltado()
    {
        var partes = SearchHighlight.Split("LECHUGA, Lechuga y lechuga", "lEcHuGa");

        CollectionAssert.AreEqual(new[] { "LECHUGA", "Lechuga", "lechuga" }, Marcados(partes));
        Assert.AreEqual("LECHUGA, Lechuga y lechuga", Unido(partes));
    }

    [TestMethod]
    [Description("Issue #44, SRCH-013: una consulta con acento resalta la palabra con el mismo acento")]
    public void Srch013_ElAcentoDeLaConsultaResaltaLaMismaPalabraAcentuada()
    {
        var partes = SearchHighlight.Split("El pulgón ataca; el pulgon no existe en castellano.", "pulgón");

        CollectionAssert.Contains(Marcados(partes), "pulgón");
        Assert.AreEqual("El pulgón ataca; el pulgon no existe en castellano.", Unido(partes));
    }

    [TestMethod]
    [Description("Issue #44, UI-026, SRCH-013: la búsqueda ignora los acentos (SearchText.Normalize), así que el resaltado también debe marcar 'pulgón' al buscar 'pulgon'")]
    public void Srch013_LaBusquedaSinAcentoResaltaLaPalabraAcentuadaQueHaCoincidido()
    {
        // El índice normaliza quitando diacríticos (SearchText.Normalize): buscar «pulgon» devuelve páginas que dicen
        // «pulgón», y el fragmento debe enseñar por qué.
        var partes = SearchHighlight.Split("Los pulgones y el pulgón verde", "pulgon");

        CollectionAssert.Contains(Marcados(partes), "pulgón",
            "El fragmento coincide en la búsqueda pero no se resalta: el resaltado distingue acentos y la búsqueda no.");
    }

    [TestMethod]
    [Description("Issue #44, UI-026, SRCH-013: el texto en forma descompuesta (vocal y tilde combinante) se marca entero y se conserva tal cual")]
    public void Srch013_LaFormaDescompuestaSeResaltaEnteraYSeConserva()
    {
        const string fragmento = "El pulgo\u0301n verde y el PULGÓN negro";
        var partes = SearchHighlight.Split(fragmento, "pulgon");

        Assert.AreEqual(fragmento, Unido(partes));
        CollectionAssert.AreEqual(new[] { "pulgo\u0301n", "PULGÓN" }, Marcados(partes));
    }

    [TestMethod]
    [Description("Issue #44, UI-026, SRCH-013: una consulta en forma descompuesta es un solo término: no marca las «n» sueltas y marca «pulgón» y «pulgon»")]
    public void Srch013_UnaConsultaDescompuestaEsUnSoloTermino()
    {
        const string consulta = "pulgo\u0301n";
        CollectionAssert.AreEqual(new[] { consulta }, SearchHighlight.Terms(consulta), "La marca combinante no parte la palabra.");

        const string fragmento = "El pulgón verde, el pulgon negro y una n suelta; nada de nuez.";
        var partes = SearchHighlight.Split(fragmento, consulta);

        Assert.AreEqual(fragmento, Unido(partes));
        CollectionAssert.AreEqual(new[] { "pulgón", "pulgon" }, Marcados(partes), "Solo las dos palabras, nunca las «n» sueltas.");
        Assert.IsFalse(partes.Any(parte => parte.Match && parte.Text == "n"));
    }

    [TestMethod]
    [Description("Issue #44, SRCH-013: un fragmento con caracteres fuera del BMP se reconstruye exacto y la palabra se marca")]
    public void Srch013_UnFragmentoConCaracteresFueraDelBmpSeReconstruyeYMarcaLaPalabra()
    {
        const string fragmento = "\U0001F600 pulgón \U0001F600";
        var partes = SearchHighlight.Split(fragmento, "pulgon");

        Assert.AreEqual(fragmento, Unido(partes));
        CollectionAssert.AreEqual(new[] { "pulgón" }, Marcados(partes));
        Assert.IsTrue(partes.All(parte => !parte.Text.Any(char.IsLowSurrogate) || parte.Text.Any(char.IsHighSurrogate)),
            "Ningún trozo parte un par sustituto.");
    }

    [TestMethod]
    [Description("Issue #44, SRCH-013: una consulta con acento también resalta la palabra sin acento, como la búsqueda")]
    public void Srch013_LaConsultaConAcentoResaltaTambienLaPalabraSinAcento()
    {
        var partes = SearchHighlight.Split("cosecha y cosechá", "cosechá");

        CollectionAssert.AreEqual(new[] { "cosecha", "cosechá" }, Marcados(partes));
    }

    [TestMethod]
    [Description("Issue #44, SRCH-013: las palabras de una frase entre comillas se resaltan una a una y sin comillas")]
    public void Srch013_UnaFraseEntreComillasResaltaSusPalabras()
    {
        var partes = SearchHighlight.Split("El riego por goteo ahorra agua; riego manual no.", "\"riego por goteo\"");

        CollectionAssert.AreEqual(new[] { "riego", "por", "goteo", "riego" }, Marcados(partes));
        Assert.DoesNotContain("\"", Unido(partes.Where(parte => parte.Match).ToArray()));
        CollectionAssert.AreEquivalent(new[] { "riego", "por", "goteo" }, SearchHighlight.Terms("\"riego por goteo\"").ToArray());
    }

    [TestMethod]
    [Description("Issue #44, SRCH-013: una palabra larga gana a su prefijo y los términos repetidos se cuentan una vez")]
    public void Srch013_LaPalabraLargaGanaASuPrefijoYLosTerminosNoSeRepiten()
    {
        var partes = SearchHighlight.Split("compostaje y compost", "compost compostaje COMPOST");

        CollectionAssert.AreEqual(new[] { "compostaje", "compost" }, Marcados(partes));
        CollectionAssert.AreEqual(new[] { "compostaje", "compost" }, SearchHighlight.Terms("compost compostaje COMPOST"));
    }

    [TestMethod]
    [Description("Issue #44, SEC-036: un fragmento con <script> sale como texto y nunca como marcado; el término buscado sigue marcado")]
    public void Sec036_UnScriptEnElFragmentoSaleComoTextoNuncaComoMarcado()
    {
        const string hostil = "<script>alert('xss')</script> y <b>negrita</b> con alert dentro";
        var partes = SearchHighlight.Split(hostil, "alert script");

        Assert.AreEqual(hostil, Unido(partes), "El texto se conserva tal cual: la vista lo codifica al escribirlo.");
        CollectionAssert.AreEqual(new[] { "script", "alert", "script", "alert" }, Marcados(partes));
        Assert.IsTrue(partes.All(parte => !parte.Match || parte.Text.IndexOfAny(['<', '>', '&']) < 0),
            "Un trozo marcado jamás contiene sintaxis de marcado.");
    }

    [TestMethod]
    [Description("Issue #44, SRCH-013: los metacaracteres de expresión regular de la consulta no se interpretan")]
    public void Srch013_LosMetacaracteresDeLaConsultaNoSeInterpretan()
    {
        var partes = SearchHighlight.Split("a.b (c) [d] *e* a+b", "(c) [d] *e* a.b a+b");

        Assert.AreEqual("a.b (c) [d] *e* a+b", Unido(partes));
        CollectionAssert.AreEqual(new[] { "a", "b", "c", "d", "e", "a", "b" }, Marcados(partes));
        CollectionAssert.AreEquivalent(new[] { "a", "b", "c", "d", "e" }, SearchHighlight.Terms("(c) [d] *e* a.b a+b"));
    }

    [TestMethod]
    [Description("Issue #44, SRCH-013: sin fragmento o sin términos no hay nada que resaltar")]
    public void Srch013_SinFragmentoOSinTerminosNoHayResaltado()
    {
        Assert.IsEmpty(SearchHighlight.Split("", "algo"));
        var sinTerminos = SearchHighlight.Split("Texto sin más", "!!! ???");
        Assert.HasCount(1, sinTerminos);
        Assert.IsFalse(sinTerminos[0].Match);
        Assert.AreEqual("Texto sin más", sinTerminos[0].Text);
        var sinCoincidencia = SearchHighlight.Split("Texto sin más", "inexistente");
        Assert.IsEmpty(Marcados(sinCoincidencia));
        Assert.AreEqual("Texto sin más", Unido(sinCoincidencia));
    }

    [TestMethod]
    [Description("Issue #44, UI-029, UI-030: Source, SourceDownload, SourceUpload y SourcePaste escapan cada segmento")]
    public void Ui030_LasRutasDeFuentesEscapanLosSegmentos()
    {
        Assert.AreEqual("/fuentes/demo/diario-del-bancal", ShellRoutes.Source("demo", "diario-del-bancal"));
        Assert.AreEqual("/fuentes/mi%20vault/a%2Fb%3Fc%23d", ShellRoutes.Source("mi vault", "a/b?c#d"));

        Assert.AreEqual("/owner/sources/demo/diario/original", ShellRoutes.SourceDownload("demo", "diario"));
        Assert.AreEqual("/owner/sources/mi%20vault/a%2Fb%3Fc%23d/original", ShellRoutes.SourceDownload("mi vault", "a/b?c#d"));

        Assert.AreEqual("/fuentes/subir", ShellRoutes.SourceUpload());
        Assert.AreEqual("/fuentes/subir?vault=demo", ShellRoutes.SourceUpload("demo"));
        Assert.AreEqual("/fuentes/subir?vault=a%26b%3Dc%20d", ShellRoutes.SourceUpload("a&b=c d"));

        Assert.AreEqual("/fuentes/pegar", ShellRoutes.SourcePaste());
        Assert.AreEqual("/fuentes/pegar?vault=demo", ShellRoutes.SourcePaste("demo"));
        Assert.AreEqual("/fuentes/pegar?vault=a%26b%3Dc%20d", ShellRoutes.SourcePaste("a&b=c d"));
    }

    [TestMethod]
    [Description("Issue #44, UI-029: el id de la fila de la lista de fuentes sigue siendo estable (la cita de una página lo usaba)")]
    public void Ui029_ElAnclaDeLaFilaConservaSuFormato()
    {
        Assert.AreEqual("fuente-demo-diario-del-bancal", ShellRoutes.SourceAnchor("demo", "diario-del-bancal"));
    }
}
