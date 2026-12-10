using System.DirectoryServices.Protocols;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using SATAxis.Domain.Entities;
using SATAxis.Application.Operations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using System.Net;
using System.Net.Sockets;
using System.Formats.Asn1;

namespace SATAxis.Application.Tests;

public sealed class OperationExecutionPolicyTests
{
    [Theory]
    [InlineData(1, 125, 250)]
    [InlineData(2, 250, 500)]
    [InlineData(3, 500, 1000)]
    [InlineData(4, 1000, 2000)]
    [InlineData(10, 1000, 2000)]
    public void RetryBackoffIsBoundedAndDoesNotSynchronizeAllExecutors(int attempt, int minimumMs, int maximumMs)
    {
        var samples = Enumerable.Range(0, 100).Select(_ => AccessImpactService.OperationRetryDelay(attempt).TotalMilliseconds).ToArray();
        Assert.All(samples, delay => Assert.InRange(delay, minimumMs, maximumMs));
        Assert.True(samples.Distinct().Count() > 1);
    }

    [Fact]
    public async Task CancellationBeforeRetryPreservesEvidenceWithoutAnotherPlatformCall()
    {
        using var cancellation = new CancellationTokenSource();
        var calls = 0;
        var evidence = new List<AccessImpactService.PlatformExecutionResult>();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => AccessImpactService.ExecuteWithRetryAsync(_ =>
        {
            calls++;
            return Task.FromResult(AccessImpactService.PlatformExecutionResult.Failed("Fallo transitorio de prueba") with { Retryable = true });
        }, 3, TechnicalPermissionIdempotencyModes.Executor, true, false, cancellation.Token,
        (result, _) => { evidence.Add(result); cancellation.Cancel(); return Task.CompletedTask; }));
        Assert.Equal(1, calls);
        Assert.Single(evidence);
        Assert.Equal(1, evidence[0].OperationAttempt);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task RealDeadlockRollsBackTheVictimAndRetriesOnlyItsBoundedOperation()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var connectionString = db.Database.GetConnectionString();
        await using (var setup = new SqlConnection(connectionString))
        {
            await setup.OpenAsync();
            await using var create = new SqlCommand("CREATE TABLE dbo.PruebaReintento (Id int PRIMARY KEY, Valor int NOT NULL); INSERT dbo.PruebaReintento VALUES (1,0),(2,0);", setup);
            await create.ExecuteNonQueryAsync();
        }
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var firstLocked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondLocked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var competitor = Task.Run(async () =>
        {
            await using var connection = new SqlConnection(connectionString);
            await connection.OpenAsync(timeout.Token);
            await using (var priority = new SqlCommand("SET DEADLOCK_PRIORITY HIGH;", connection)) await priority.ExecuteNonQueryAsync(timeout.Token);
            await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(timeout.Token);
            await using (var second = new SqlCommand("UPDATE dbo.PruebaReintento SET Valor=Valor+1 WHERE Id=2;", connection, transaction)) await second.ExecuteNonQueryAsync(timeout.Token);
            secondLocked.SetResult();
            await firstLocked.Task.WaitAsync(timeout.Token);
            await using (var first = new SqlCommand("UPDATE dbo.PruebaReintento SET Valor=Valor+1 WHERE Id=1;", connection, transaction)) await first.ExecuteNonQueryAsync(timeout.Token);
            await transaction.CommitAsync(timeout.Token);
        });
        var calls = 0;
        var errors = new List<int>();
        var evidence = new List<AccessImpactService.PlatformExecutionResult>();
        try
        {
            var result = await AccessImpactService.ExecuteWithRetryAsync(async ct =>
            {
                calls++;
                await using var connection = new SqlConnection(connectionString);
                await connection.OpenAsync(ct);
                await using (var priority = new SqlCommand("SET DEADLOCK_PRIORITY LOW;", connection)) await priority.ExecuteNonQueryAsync(ct);
                await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(ct);
                try
                {
                    await using (var first = new SqlCommand("UPDATE dbo.PruebaReintento SET Valor=Valor+1 WHERE Id=1;", connection, transaction)) await first.ExecuteNonQueryAsync(ct);
                    if (calls == 1) { firstLocked.SetResult(); await secondLocked.Task.WaitAsync(ct); }
                    await using (var second = new SqlCommand("UPDATE dbo.PruebaReintento SET Valor=Valor+1 WHERE Id=2;", connection, transaction)) await second.ExecuteNonQueryAsync(ct);
                    await transaction.CommitAsync(ct);
                    return AccessImpactService.PlatformExecutionResult.Success("Transacción confirmada");
                }
                catch (SqlException error)
                {
                    errors.Add(error.Number);
                    Assert.Null(transaction.Connection); // SQL Server ya terminó la transacción víctima.
                    return AccessImpactService.PlatformExecutionResult.Failed("Transacción revertida por SQL Server") with { Retryable = AccessOperationExecutionPolicy.IsTransient(error) };
                }
            }, 1, TechnicalPermissionIdempotencyModes.Executor, true, false, timeout.Token,
                (result, _) => { evidence.Add(result); return Task.CompletedTask; });
            await competitor;
            Assert.True(result.Verified);
            Assert.Equal(2, calls);
            Assert.Equal(new[] { 1205 }, errors);
            Assert.Equal(new int?[] { 1, 2 }, evidence.Select(record => record.OperationAttempt));
            Assert.False(evidence[0].Verified);
            Assert.True(evidence[1].Verified);
            await using var check = new SqlConnection(connectionString);
            await check.OpenAsync();
            await using var command = new SqlCommand("SELECT COUNT(*) FROM dbo.PruebaReintento WHERE Valor=2;", check);
            Assert.Equal(2, Convert.ToInt32(await command.ExecuteScalarAsync()));
        }
        finally
        {
            timeout.Cancel();
            try { await competitor; } catch (OperationCanceledException) { }
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LdapRequestReturnsItsResponseOrAbandonsThePendingWait(bool cancel)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var cancellation = new CancellationTokenSource();
        using var connection = new ActiveDirectoryOperationConnection(
            new LdapDirectoryIdentifier("127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port), cancellation.Token)
        { AuthType = AuthType.Anonymous, AutoBind = false, Timeout = TimeSpan.FromSeconds(10) };
        var sending = Task.Run(() => connection.SendRequest(new SearchRequest("", "(objectClass=*)", SearchScope.Base)));
        using var client = await listener.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(5));
        var header = new byte[2];
        await client.GetStream().ReadExactlyAsync(header).AsTask().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(0x30, header[0]);
        var length = (int)header[1];
        if ((length & 0x80) != 0)
        {
            var encodedLength = new byte[length & 0x7f];
            await client.GetStream().ReadExactlyAsync(encodedLength);
            length = encodedLength.Aggregate(0, (value, next) => (value << 8) | next);
        }
        var body = new byte[length];
        await client.GetStream().ReadExactlyAsync(body).AsTask().WaitAsync(TimeSpan.FromSeconds(5));
        var messageId = new AsnReader(body, AsnEncodingRules.BER).ReadInteger();
        if (cancel)
        {
            cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => sending.WaitAsync(TimeSpan.FromSeconds(2)));
        }
        else
        {
            // Respuesta LDAP SearchResultDone correcta, con el mismo ID de mensaje.
            var response = new AsnWriter(AsnEncodingRules.BER);
            using (response.PushSequence())
            {
                response.WriteInteger(messageId);
                using (response.PushSequence(new Asn1Tag(TagClass.Application, 5, true)))
                {
                    response.WriteEnumeratedValue(ResultCode.Success);
                    response.WriteOctetString([]);
                    response.WriteOctetString([]);
                }
            }
            await client.GetStream().WriteAsync(response.Encode());
            Assert.IsType<SearchResponse>(await sending.WaitAsync(TimeSpan.FromSeconds(2)));
            cancellation.Cancel();
        }
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Task.Run(() => connection.SendRequest(new SearchRequest("", "(objectClass=*)", SearchScope.Base))));
    }

    [Fact]
    public async Task LdapCancellationInterruptsThePendingBind()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var cancellation = new CancellationTokenSource();
        var opening = Task.Run(() => ActiveDirectoryLdapConnectionFactory.Open("127.0.0.1",
            ((IPEndPoint)listener.LocalEndpoint).Port, false, false, 5, "Anonymous", null, null, null, cancellation.Token));
        using var client = await listener.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(5));
        // Servidor local deliberadamente silencioso: no hay credenciales ni conexión a AD real.
        var cancel = Task.Run(() => cancellation.Cancel());
        var completed = await Task.WhenAny(opening, Task.Delay(TimeSpan.FromSeconds(2))) == opening;
        client.Close();
        await cancel.WaitAsync(TimeSpan.FromSeconds(6));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => { using var connection = await opening; });
        Assert.True(completed, "La cancelación debe interrumpir el bind sin esperar el timeout LDAP.");
    }

    [Fact]
    public void DisabledQueryCannotBeUsedToRepeatAnUncertainWrite()
    {
        var connector = new Connector();
        typeof(Connector).GetProperty(nameof(Connector.TechnicalConnection))!.SetValue(connector, new TechnicalConnection { Type = "PowerShell" });
        var permission = new TechnicalPermission { Code = "Prueba" };
        var operations = new[] {
            new TechnicalPermissionOperation { OperationType = "Grant", ExecutionMode = "Automatic", CommandTemplate = "Asignar" },
            new TechnicalPermissionOperation { OperationType = "Query", ExecutionMode = "Unavailable", CommandTemplate = "Consultar" },
        };
        Assert.Empty(AccessImpactService.BuildRuntimeCommand(permission, operations, "Grant", connector, [])!.QueryCommandTemplate);
    }

    [Theory]
    [InlineData("Grant", "{\"permissionPresent\":true}", true, 0, true)]
    [InlineData("Grant", "{\"permissionPresent\":false}", true, 1, true)]
    [InlineData("Revoke", "{\"permissionPresent\":false}", true, 0, true)]
    [InlineData("Revoke", "{\"permissionPresent\":true}", true, 1, true)]
    [InlineData("Grant", "{}", true, 0, false)]
    [InlineData("Grant", "{\"permissionPresent\":false}", false, 0, false)]
    [InlineData("Rollback", "{\"permissionPresent\":false}", true, 0, false)]
    public async Task UncertainEffectsRequireKnownStateBeforeAnotherWrite(string operation, string observation, bool queryAvailable, int writes, bool verified)
    {
        var calls = 0;
        var result = await AccessImpactService.ExecuteAfterUncertainAttemptAsync(operation, queryAvailable,
            _ => Task.FromResult(AccessImpactService.PlatformExecutionResult.Success("consultado", observation)),
            _ => { calls++; return Task.FromResult(AccessImpactService.PlatformExecutionResult.Success("aplicado")); }, CancellationToken.None);
        Assert.Equal(writes, calls);
        Assert.Equal(verified, result.Verified);
        Assert.False(result.Retryable);
    }

    [Fact]
    public void AContradictoryRetryConfigurationIsRejected()
        => Assert.Throws<InvalidOperationException>(() => ConnectorOperationConfigurationService.ValidateRetryConfiguration(1, "None"));

    [Fact]
    public void InheritanceUsesEachMechanismAndCustomOverridesDoNotBorrowNativeRetryGuarantees()
    {
        var mechanism = new ConnectorAccessMechanismConfiguration { Id = Guid.NewGuid(), Name = "Procedimiento", Kind = "SqlCustomCommand",
            Operations = [new() { OperationType = "Grant", CommandTemplate = "EXEC dbo.Asignar", TimeoutSeconds = 125, MaxRetries = 2, IdempotencyMode = "Executor" }] };
        var connector = new Connector { OperationalConfigurationJson = JsonSerializer.Serialize(new { mechanisms = new[] { mechanism } }, new JsonSerializerOptions(JsonSerializerDefaults.Web)) };
        typeof(Connector).GetProperty(nameof(Connector.TechnicalConnection))!.SetValue(connector, new TechnicalConnection { Type = "SqlServer" });
        var inherited = ConnectorOperationConfigurationService.Resolve(connector, null,
            new TechnicalPermissionOperation { OperationType = "Grant", ExecutionMode = "InheritConnector" }, mechanism.Id);
        Assert.Equal(125, inherited.TimeoutSeconds);
        Assert.Equal(2, inherited.MaxRetries);
        var own = ConnectorOperationConfigurationService.Resolve(connector, null,
            new TechnicalPermissionOperation { OperationType = "Grant", ExecutionMode = "Automatic", CommandTemplate = "EXEC dbo.Otro" }, mechanism.Id);
        Assert.Equal("None", own.IdempotencyMode);
        Assert.Equal(0, own.MaxRetries);
        var role = ConnectorOperationConfigurationService.Resolve(connector, null,
            new TechnicalRoleOperation { OperationType = "Grant", ConfigurationSource = "Override", ExecutionMode = "Automatic", CommandTemplate = "EXEC dbo.Otro" });
        Assert.Equal("None", role.IdempotencyMode);
        Assert.Equal(0, role.MaxRetries);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SqlCommandsShareOneAttemptDeadlineAndCancellationRollsBackItsTransaction()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        await using var connection = new SqlConnection(db.Database.GetConnectionString());
        await connection.OpenAsync();
        await using (var setup = new SqlCommand("CREATE TABLE dbo.PruebaTiempo (Valor int NOT NULL);", connection)) await setup.ExecuteNonQueryAsync();
        var result = await AccessImpactService.ExecuteTimedAttemptAsync(async ct =>
        {
            await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(ct);
            try
            {
                await using var first = new SqlCommand("INSERT dbo.PruebaTiempo VALUES (1); WAITFOR DELAY '00:00:03';", connection, transaction) { CommandTimeout = 30 };
                await first.ExecuteNonQueryAsync(ct);
                await using var second = new SqlCommand("WAITFOR DELAY '00:00:03';", connection, transaction) { CommandTimeout = 30 };
                await second.ExecuteNonQueryAsync(ct);
                await transaction.CommitAsync(ct);
                return AccessImpactService.PlatformExecutionResult.Success("no alcanzado");
            }
            catch
            {
                await transaction.RollbackAsync(CancellationToken.None);
                // SqlClient puede devolver SqlException al cancelar; el ejecutor de plataforma
                // convierte esa cancelación antes de devolver el control al límite del intento.
                ct.ThrowIfCancellationRequested();
                throw;
            }
        }, 5, CancellationToken.None);
        Assert.False(result.Verified);
        Assert.True(result.Retryable);
        await using var check = new SqlCommand("SELECT COUNT(*) FROM dbo.PruebaTiempo;", connection);
        Assert.Equal(0, (int)(await check.ExecuteScalarAsync())!);
    }

    [Theory]
    [InlineData("None", true, 1)]
    [InlineData("Executor", false, 1)]
    [InlineData("Executor", true, 3)]
    public async Task OnlyIdempotentTransientFailuresCanBeRepeated(string idempotency, bool transient, int expected)
    {
        var calls = 0;
        var evidence = new List<AccessImpactService.PlatformExecutionResult>();
        await AccessImpactService.ExecuteWithRetryAsync(_ =>
        {
            calls++;
            return Task.FromResult(AccessImpactService.PlatformExecutionResult.Failed("fallo de prueba") with { Retryable = transient });
        }, 2, idempotency, true, false, CancellationToken.None,
            (result, _) => { evidence.Add(result); return Task.CompletedTask; });
        Assert.Equal(expected, calls);
        Assert.Equal(expected, evidence.Count);
    }

    [Theory]
    [InlineData(49, false)]
    [InlineData(50, false)]
    [InlineData(81, true)]
    [InlineData(85, true)]
    public void LdapCredentialsAndPermissionsDoNotRetry(int code, bool expected)
        => Assert.Equal(expected, AccessOperationExecutionPolicy.IsTransient(new LdapException(code)));

    [Fact]
    public async Task AttemptDeadlineCancelsTheEntireOperationAndWaitsForItsCleanup()
    {
        var cleaned = false;
        var result = await AccessImpactService.ExecuteTimedAttemptAsync(async ct =>
        {
            try { await Task.Delay(Timeout.Infinite, ct); }
            finally { cleaned = true; }
            return AccessImpactService.PlatformExecutionResult.Success("no alcanzado");
        }, 5, CancellationToken.None);
        Assert.True(cleaned);
        Assert.False(result.Verified);
        Assert.True(result.Retryable);
    }

    [Fact]
    public async Task UserCancellationNeverBecomesARetryableTimeout()
    {
        using var cancellation = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => AccessImpactService.ExecuteTimedAttemptAsync(ct =>
        {
            cancellation.Cancel();
            ct.ThrowIfCancellationRequested();
            return Task.FromResult(AccessImpactService.PlatformExecutionResult.Success("no alcanzado"));
        }, 5, cancellation.Token));
    }

    [Theory]
    [InlineData("ActiveDirectoryLdap", "Grant", null, null, true)]
    [InlineData("ActiveDirectoryLdap", "Rollback", null, null, false)]
    [InlineData("SqlServer", "Grant", null, "SqlDatabaseRole", true)]
    [InlineData("SqlServer", "Grant", "EXEC dbo.Asignar", "SqlDatabaseRole", false)]
    [InlineData("SqlServer", "Query", null, "SqlCustomCommand", false)]
    [InlineData("PowerShell", "Query", null, null, false)]
    public void NativeGuaranteeDependsOnTheActualOperation(string type, string operation, string? command, string? mechanism, bool expected)
        => Assert.Equal(expected, AccessOperationExecutionPolicy.HasNativeIdempotency(type, operation, command, mechanism));
}
