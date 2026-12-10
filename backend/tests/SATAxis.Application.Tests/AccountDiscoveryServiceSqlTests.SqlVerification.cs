using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Diagnostics;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class AccountDiscoveryServiceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SqlCaptureVerificationMeasuresRepeatedFreshIdentityChecks()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        var connector = await db.Connectors.Include(x => x.TechnicalConnection).SingleAsync();
        var account = new Account { PersonId = seed.Person, Username = "nova\\jperez",
            TechnicalPlatformId = connector.TechnicalConnection.TechnicalPlatformId };
        db.Add(account);
        await db.SaveChangesAsync();
        var service = new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), null!, new TestProtector());
        Assert.Equal("1", (await service.ResolveSqlAccountForCaptureAsync(account, connector, seed.Application, default)).ExternalAccountId);

        using var session = new CertificationPerformanceSession(Guid.NewGuid(), null);
        for (var i = 0; i < 8; i++)
            Assert.True(await service.VerifyCapturedSqlAccountAsync(account, connector, seed.Application,
                1, account.Username, default, "1"));
        var report = session.Finish(Guid.NewGuid(), "Completada");
        _performanceOutput.WriteLine("Verificaciones SQL repetidas, base aislada: " + JsonSerializer.Serialize(report));
        Assert.Equal(8, report.Measurements.Single(x => x.Phase == "identidad.parametros").Invocations);
        foreach (var phase in new[] { "identidad.enlace", "identidad.relacion", "identidad.consultaexterna", "identidad.persistencia" })
        {
            var metric = Assert.Single(report.Measurements.Where(x => x.Phase == phase));
            Assert.Equal(8, metric.Invocations);
            Assert.Equal(0, metric.InterruptedInvocations);
            Assert.Equal(connector.PublicId, metric.ConnectorId);
        }
        Assert.Null(db.Database.CurrentTransaction);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SqlCaptureVerificationObservesParameterIdentityAndRouteChangesBetweenCalls()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        var connector = await db.Connectors.Include(x => x.TechnicalConnection).SingleAsync();
        var account = new Account { PersonId = seed.Person, Username = "nova\\jperez",
            TechnicalPlatformId = connector.TechnicalConnection.TechnicalPlatformId };
        db.Add(account);
        await db.SaveChangesAsync();
        var service = new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), null!, new TestProtector());
        Task<bool> Verify(string name = "nova\\jperez", string id = "1") =>
            service.VerifyCapturedSqlAccountAsync(account, connector, seed.Application, 1, name, default, id);
        Assert.True(await Verify());
        Assert.False(await Verify(id: "2"));

        // Un cambio de parámetros entre llamadas se debe leer aun con el mismo servicio.
        await using (var edit = fixture.CreateContext())
        {
            edit.TechnicalConnectionParameters.Add(new() { TechnicalConnectionId = connector.TechnicalConnectionId,
                Key = "connectionString", Value = "Cadena inválida de prueba", IsSensitive = true });
            await edit.SaveChangesAsync();
        }
        Assert.False(await Verify());
        Assert.Equal("1", (await db.AccountTechnicalConnections.SingleAsync()).ExternalAccountId);
        await using (var edit = fixture.CreateContext())
        {
            edit.Remove(await edit.TechnicalConnectionParameters.SingleAsync());
            await edit.SaveChangesAsync();
        }
        Assert.True(await Verify());

        await db.Database.ExecuteSqlRawAsync("UPDATE dbo.DiscoveryUsers SET Username=N'renombrada' WHERE Id=1;");
        Assert.False(await Verify());
        Assert.True(await Verify("renombrada"));
        await db.Database.ExecuteSqlRawAsync("DELETE dbo.DiscoveryUsers WHERE Id=1;");
        Assert.False(await Verify("renombrada"));
        await db.Database.ExecuteSqlRawAsync("INSERT dbo.DiscoveryUsers VALUES (4,N'nova\\jperez');");
        Assert.False(await Verify(id: "4"));
        Assert.Equal("1", (await db.AccountTechnicalConnections.SingleAsync()).ExternalAccountId);

        // El vínculo de Aplicación también se consulta de nuevo; no se comparte autorización.
        await using (var edit = fixture.CreateContext())
        {
            (await edit.BusinessApplicationConnectors.SingleAsync()).IsDeleted = true;
            await edit.SaveChangesAsync();
        }
        Assert.False(await Verify());
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.VerifyCapturedSqlAccountAsync(
            account, connector, seed.Application, 1, account.Username, cancelled.Token, "1"));
        Assert.Null(db.Database.CurrentTransaction);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SqlCaptureVerificationKeepsApplicationArgumentsAndCancelsBlockedExternalRead()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        var connector = await db.Connectors.Include(x => x.TechnicalConnection).SingleAsync();
        connector.OperationalConfigurationJson = JsonSerializer.Serialize(new
        {
            accountSource = "Custom",
            lookupByNameCommandTemplate = "SELECT TOP(2) Id AS ExternalAccountId, Username AS ResolvedAccountName FROM dbo.DiscoveryUsers WITH (READCOMMITTEDLOCK) WHERE Username=@UserName AND @ApplicationCode=N'SAT';",
            lookupByExternalIdCommandTemplate = "SELECT TOP(2) Id AS ExternalAccountId, Username AS ResolvedAccountName FROM dbo.DiscoveryUsers WITH (READCOMMITTEDLOCK) WHERE CONVERT(nvarchar(512),Id)=@ExternalAccountId AND @ApplicationCode=N'SAT';"
        });
        var other = new BusinessApplication { Code = "OTHER", Name = "Otra ruta de prueba" };
        var account = new Account { PersonId = seed.Person, Username = "nova\\jperez",
            TechnicalPlatformId = connector.TechnicalConnection.TechnicalPlatformId };
        db.AddRange(other, account);
        await db.SaveChangesAsync();
        db.BusinessApplicationConnectors.Add(new() { BusinessApplicationId = other.Id, ConnectorId = connector.Id });
        await db.SaveChangesAsync();
        var service = new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), null!, new TestProtector());
        Task<bool> Verify(long applicationId, CancellationToken token = default) =>
            service.VerifyCapturedSqlAccountAsync(account, connector, applicationId, 1, account.Username, token, "1");
        Assert.True(await Verify(seed.Application));
        Assert.False(await Verify(other.Id));
        Assert.True(await Verify(seed.Application));
        await using (var edit = fixture.CreateContext())
        {
            var link = await edit.BusinessApplicationConnectors.SingleAsync(x => x.BusinessApplicationId == seed.Application);
            link.IsDeleted = true;
            await edit.SaveChangesAsync();
            Assert.False(await Verify(seed.Application));
            link.IsDeleted = false;
            await edit.SaveChangesAsync();
        }
        Assert.True(await Verify(seed.Application));
        var identityVersion = (await db.AccountTechnicalConnections.AsNoTracking().SingleAsync()).RowVersion;

        // Otra conexión retiene la tabla externa; cancelar debe cortar la espera y liberar recursos.
        await using (var blocker = new SqlConnection(db.Database.GetDbConnection().ConnectionString))
        {
            await blocker.OpenAsync();
            await using var transaction = (SqlTransaction)await blocker.BeginTransactionAsync();
            await using var command = new SqlCommand("SELECT COUNT(*) FROM dbo.DiscoveryUsers WITH (TABLOCKX,HOLDLOCK);", blocker, transaction);
            await command.ExecuteScalarAsync();
            using var session = new CertificationPerformanceSession(Guid.NewGuid(), null);
            using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var pending = Verify(seed.Application, cancel.Token);
            await using var waiting = new SqlCommand("SELECT COUNT(*) FROM sys.dm_exec_requests WHERE blocking_session_id=@@SPID;", blocker, transaction) { CommandTimeout = 2 };
            var deadline = DateTime.UtcNow.AddSeconds(2);
            var blocked = false;
            while (DateTime.UtcNow < deadline && !pending.IsCompleted)
            {
                if (Convert.ToInt32(await waiting.ExecuteScalarAsync()) > 0) { blocked = true; break; }
                await Task.Delay(20);
            }
            cancel.Cancel();
            var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
            Assert.True(blocked, "La lectura externa debe estar bloqueada en SQL antes de cancelar.");
            if (error.InnerException is SqlException sql)
                _performanceOutput.WriteLine($"Cancelación SQL conservada: código {sql.Number}, tipo {sql.GetType().Name}.");
            var report = session.Finish(Guid.NewGuid(), "Cancelada");
            Assert.Equal(1, report.Measurements.Single(x => x.Phase == "identidad.consultaexterna").InterruptedInvocations);
            Assert.DoesNotContain(report.Measurements, x => x.Phase == "identidad.persistencia");
            Assert.Null(db.Database.CurrentTransaction);
            await transaction.RollbackAsync();
        }
        Assert.Equal(identityVersion, (await db.AccountTechnicalConnections.AsNoTracking().SingleAsync()).RowVersion);
        Assert.True(await Verify(seed.Application));
        await using (var edit = fixture.CreateContext())
        {
            (await edit.BusinessApplications.SingleAsync(x => x.Id == seed.Application)).Code = "CHANGED";
            await edit.SaveChangesAsync();
        }
        Assert.False(await Verify(seed.Application));
    }
}
