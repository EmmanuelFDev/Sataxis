using System.ComponentModel.DataAnnotations;
using System.Security.Principal;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Application.Abstractions;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.DbInstaller;

internal static class InstallerAdministrativeRecovery
{
    internal static async Task<int> RunAsync(IServiceProvider services)
    {
        if (!OperatingSystem.IsWindows())
        {
            Console.Error.WriteLine("La recuperación administrativa requiere una consola Windows.");
            return 2;
        }

        using var identity = WindowsIdentity.GetCurrent();
        if (!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator) || Console.IsInputRedirected)
        {
            Console.Error.WriteLine("Ejecute la recuperación desde una consola interactiva elevada.");
            return 2;
        }

        Console.Write("Motivo de la recuperación: ");
        var reason = Console.ReadLine() ?? string.Empty;
        var password = ReadPassword("Nueva contraseña del administrador inicial: ");
        if (password != ReadPassword("Repita la contraseña: "))
        {
            Console.Error.WriteLine("Las contraseñas no coinciden.");
            return 2;
        }

        var actor = new WindowsOperator(identity.Name);
        var db = services.GetRequiredService<SataxisDbContext>();
        var audit = new AuditWriter(db, actor, NullLogger<AuditWriter>.Instance);
        var recovery = new AdministrativeRecoveryService(db, services.GetRequiredService<IPasswordHasher>(), audit);
        try
        {
            await recovery.RestoreAsync(actor.Username, password, reason);
            Console.WriteLine($"Acceso recuperado y auditado. Correlación: {actor.CorrelationId}");
            return 0;
        }
        catch (ValidationException error)
        {
            Console.Error.WriteLine(error.Message);
        }
        catch (Exception)
        {
            Console.Error.WriteLine($"No se pudo confirmar la recuperación administrativa. Correlación: {actor.CorrelationId}. Verifique la conexión SQL y el registro de auditoría antes de repetir.");
        }
        return 12;
    }

    private static string ReadPassword(string prompt)
    {
        Console.Write(prompt);
        var password = new StringBuilder();
        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter)
            {
                Console.WriteLine();
                return password.ToString();
            }
            if (key.Key == ConsoleKey.Backspace && password.Length > 0)
                password.Length--;
            else if (!char.IsControl(key.KeyChar) && password.Length < 1025)
                password.Append(key.KeyChar);
        }
    }

    private sealed class WindowsOperator(string name) : ICurrentSysUserService
    {
        public Guid? SysUserPublicId => null;
        public string Username => name;
        public IReadOnlyList<string> Roles => [];
        public string IpAddress => string.Empty;
        public string UserAgent => "SATAxis.DbInstaller";
        public string CorrelationId { get; } = Guid.NewGuid().ToString("D");
        public string RequestPath => string.Empty;
        public string HttpMethod => string.Empty;
    }
}
