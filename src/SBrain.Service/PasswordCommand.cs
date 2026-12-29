using System.Text;
using Microsoft.Data.Sqlite;

namespace SBrain.Service;

/// <summary>Orden <c>sbrain password set</c> (DEP-041): fija o restablece la contraseña del propietario.</summary>
internal static class PasswordCommand
{
    private const int Failed = 1;
    private const int WrongUsage = 2;

    internal static bool Matches(string[] args) => args is ["password", ..];

    internal static int Run(string[] args, string dataDirectory) =>
        Run(args, dataDirectory, Console.IsInputRedirected ? _ => Console.In.ReadLine() : ReadHidden, Console.Error);

    /// <param name="read">Lee una de las dos entradas, con el texto que la pide; <c>null</c> si la entrada se ha acabado.</param>
    internal static int Run(string[] args, string dataDirectory, Func<string, string?> read, TextWriter error)
    {
        // Ningún otro argumento: la contraseña quedaría en el historial y en la lista de procesos.
        if (args is not ["password", "set"])
        {
            error.WriteLine("Uso: sbrain password set");
            error.WriteLine("La contraseña se pide dos veces por la entrada estándar; no se admite como argumento.");
            return WrongUsage;
        }
        var first = read("Contraseña nueva: ");
        var second = read("Repita la contraseña: ");
        if (string.IsNullOrEmpty(first))
        {
            error.WriteLine("No se ha indicado ninguna contraseña.");
            return Failed;
        }
        if (first != second)
        {
            error.WriteLine("Las dos contraseñas no coinciden. No se ha cambiado nada.");
            return Failed;
        }
        try
        {
            // El servicio puede estar en marcha y tener reservado el volumen: la orden solo escribe en la base.
            using var state = InstallationState.OpenShared(dataDirectory);
            state.SetOwnerPassword(first, TimeProvider.System.GetUtcNow());
        }
        catch (ArgumentException problem)
        {
            error.WriteLine(problem.Message);
            return Failed;
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or InvalidDataException
            or SqliteException)
        {
            error.WriteLine($"No se ha podido guardar la contraseña en {dataDirectory}: {problem.Message}");
            return Failed;
        }
        error.WriteLine("Contraseña fijada. Se han cerrado las sesiones abiertas.");
        return 0;
    }

    private static string ReadHidden(string prompt)
    {
        Console.Error.Write(prompt);
        var text = new StringBuilder();
        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter || key.KeyChar is '\r' or '\n')
            {
                Console.Error.WriteLine();
                return text.ToString();
            }
            if (key.Key == ConsoleKey.Backspace)
            {
                text.Length = Math.Max(0, text.Length - 1);
            }
            else if (!char.IsControl(key.KeyChar))
            {
                text.Append(key.KeyChar);
            }
        }
    }
}
