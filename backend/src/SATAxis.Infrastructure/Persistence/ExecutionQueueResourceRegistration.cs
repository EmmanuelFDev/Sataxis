using System.Security.Cryptography;
using System.Text;
using System.Diagnostics;
using SATAxis.Application.Common;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Persistence;

internal static class ExecutionQueueResourceRegistration
{
    internal static async Task AcquireAsync(SataxisDbContext db, IEnumerable<string> resourceKeys, CancellationToken ct)
    {
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(TimeSpan.FromSeconds(15));
        var watch = Stopwatch.StartNew();
        foreach (var key in resourceKeys.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            // El hash evita truncar claves largas en SQL; se conserva la identidad canónica del recurso.
            var resource = "SATAxis.ExecutionQueue.Resource:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
            try { await RegistrationSqlLock.AcquireAsync(db, resource, budget.Token); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                // El plazo del lote es indisponibilidad temporal; no una cancelación del usuario.
                throw new RegistrationReservationException(-1, resource, 1, watch.ElapsedMilliseconds);
            }
        }
    }
}
