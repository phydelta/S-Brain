using SBrain.Service;

namespace SBrain.Vault.Tests;

/// <summary>Issue #93 (DEP-041): orden <c>sbrain password set</c>.</summary>
[TestClass]
public sealed class PasswordCommandTests
{
    private const string Clave = "clave-propietario-12";
    private readonly DirectoryInfo _datos = Directory.CreateTempSubdirectory("sbrain-password-");

    [TestCleanup]
    public void Limpiar() => _datos.Delete(recursive: true);

    [TestMethod]
    public void ConElServicioEnMarcha_FijaLaContrasenaYCierraLasSesiones()
    {
        using var servicio = new InstallationState(_datos.FullName);
        servicio.SetOwnerPassword("la-contrasena-anterior", DateTimeOffset.UtcNow);
        var sesion = servicio.PasswordEpoch();

        var (codigo, salida) = Ejecutar(["password", "set"], Clave, Clave);

        Assert.AreEqual(0, codigo, salida);
        Assert.AreNotEqual(sesion, servicio.PasswordEpoch());
        Assert.IsTrue(servicio.AuthenticateOwner(Clave, "127.0.0.1", DateTimeOffset.UtcNow));
        Assert.DoesNotContain(Clave, salida);
        using var conexion = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={servicio.Database};Pooling=False");
        conexion.Open();
        using var consulta = conexion.CreateCommand();
        consulta.CommandText = "SELECT COUNT(*) FROM owner_login_events WHERE address = 'system' AND outcome = 'ok';";
        Assert.AreEqual(2L, consulta.ExecuteScalar(), "SEC-044: un evento por cada cambio.");
    }

    [TestMethod]
    public void ElVolumenSigueReservadoParaUnaSolaInstancia()
    {
        using var servicio = new InstallationState(_datos.FullName);
        Assert.Throws<IOException>(() => new InstallationState(_datos.FullName), "ARQ-012");
    }

    [TestMethod]
    [DataRow(Clave, "clave-propietario-13", "no coinciden", DisplayName = "distintas")]
    [DataRow(Clave, null, "no coinciden", DisplayName = "falta la segunda")]
    [DataRow("corta", "corta", "al menos 12 caracteres", DisplayName = "corta")]
    [DataRow("", "", "ninguna contraseña", DisplayName = "vacía")]
    [DataRow(null, null, "ninguna contraseña", DisplayName = "sin entrada")]
    public void EntradaNoValida_AvisaSinTrazaYNoCambiaNada(string? primera, string? segunda, string mensaje)
    {
        var (codigo, salida) = Ejecutar(["password", "set"], primera, segunda);

        Assert.AreEqual(1, codigo);
        Assert.Contains(mensaje, salida);
        Assert.DoesNotContain("Exception", salida);
        using var estado = new InstallationState(_datos.FullName);
        Assert.IsFalse(estado.HasOwnerPassword());
    }

    [TestMethod]
    [DataRow("password", "set", Clave)]
    [DataRow("password", Clave)]
    [DataRow("password")]
    public void LaContrasenaNoSeAdmiteComoArgumento(params string[] argumentos)
    {
        Assert.IsTrue(PasswordCommand.Matches(argumentos), "No debe arrancar el servicio.");
        var (codigo, salida) = Ejecutar(argumentos, Clave, Clave);

        Assert.AreEqual(2, codigo);
        Assert.Contains("Uso: sbrain password set", salida);
        Assert.DoesNotContain(Clave, salida);
        using var estado = new InstallationState(_datos.FullName);
        Assert.IsFalse(estado.HasOwnerPassword());
    }

    [TestMethod]
    public void SinAccesoALosDatos_AvisaSinTraza()
    {
        var fichero = Path.Combine(_datos.FullName, "fichero");
        File.WriteAllText(fichero, "");
        var error = new StringWriter();

        Assert.AreEqual(1, PasswordCommand.Run(["password", "set"], fichero, _ => Clave, error));
        Assert.Contains("No se ha podido guardar", error.ToString());
        Assert.DoesNotContain("   at ", error.ToString());
    }

    private (int Codigo, string Salida) Ejecutar(string[] argumentos, params string?[] entradas)
    {
        var pendientes = new Queue<string?>(entradas);
        var error = new StringWriter();
        return (PasswordCommand.Run(argumentos, _datos.FullName, _ => pendientes.Dequeue(), error), error.ToString());
    }
}
