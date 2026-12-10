using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using SATAxis.Api.Security;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Auth;
using SATAxis.Application.Configuration;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Auth;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class ExternalDirectoryTechnicalConnectionSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task InstallerCreatesAndUpdatesItsAdministratorOnTheFinalInitialSchema()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "installer", "internal", "Invoke-SATAxisEnterpriseInstall.ps1"))) root = root.Parent;
        Assert.NotNull(root);
        var script = await File.ReadAllTextAsync(Path.Combine(root!.FullName, "installer", "internal", "Invoke-SATAxisEnterpriseInstall.ps1"));
        var section = script.IndexOf("function Invoke-SeedAdmin", StringComparison.Ordinal);
        var marker = script.IndexOf("DECLARE @UserId bigint = NULL;", section, StringComparison.Ordinal);
        var start = script.LastIndexOf("$sql = @\"", marker, StringComparison.Ordinal) + "$sql = @\"".Length;
        var end = script.IndexOf("\"@", marker, StringComparison.Ordinal);
        var sql = script[start..end].Replace("$u", "N'directory-installer-admin'", StringComparison.Ordinal)
            .Replace("$e", "N'installer@example.invalid'", StringComparison.Ordinal)
            .Replace("$d", "N'Administrador de prueba'", StringComparison.Ordinal)
            .Replace("$h", "N'hash-exclusivo-de-la-base-temporal'", StringComparison.Ordinal);
        await using var db = fixture.CreateContext();
        await db.Database.ExecuteSqlRawAsync(sql);
        var first = await db.SysUsers.AsNoTracking().SingleAsync();
        await db.Database.ExecuteSqlRawAsync(sql.Replace("N'Administrador de prueba'", "N'Administrador actualizado'", StringComparison.Ordinal));
        var updated = await db.SysUsers.AsNoTracking().SingleAsync();
        Assert.Equal(first.PublicId, updated.PublicId);
        Assert.Equal("Administrador actualizado", updated.DisplayName);
        Assert.Equal(SysAuthenticationSources.Internal, updated.AuthenticationSource);
        Assert.True(updated.IsActive);
        var person = new Person { EmployeeNumber = "QA-INSTALLER-PROFILE", FirstName = "Ana", LastName = "Perfil", Email = "ana.perfil@example.invalid" };
        db.Persons.Add(person); await db.SaveChangesAsync();
        var administrator = await db.SysUsers.SingleAsync();
        administrator.PersonId = person.Id; await db.SaveChangesAsync();
        await db.Database.ExecuteSqlRawAsync(sql);
        db.ChangeTracker.Clear();
        administrator = await db.SysUsers.SingleAsync();
        Assert.Equal(person.Email, administrator.Email);
        Assert.Equal(person.FullName, administrator.DisplayName);
        Assert.Equal("directory-installer-admin", administrator.Username);
        var contractStart = script.IndexOf("foreach ($property in @('enabled'", section, StringComparison.Ordinal);
        var contractEnd = script.IndexOf(")) {", contractStart, StringComparison.Ordinal);
        var directory = JsonSerializer.SerializeToElement(new ExternalDirectoryStatusDto(false, false, "ActiveDirectory", "", 389, false, "", "", false, true, false), new JsonSerializerOptions(JsonSerializerDefaults.Web)
        { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull });
        foreach (System.Text.RegularExpressions.Match property in System.Text.RegularExpressions.Regex.Matches(script[contractStart..contractEnd], "'([^']+)'"))
            Assert.True(directory.TryGetProperty(property.Groups[1].Value, out _), $"El instalador requiere una propiedad inexistente: {property.Groups[1].Value}.");
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task DirectoryConfigurationAndMaintenanceAreAtomicAndApplyTheAdSessionPolicy()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        Guid first, second;
        await using (var db = fixture.CreateContext())
        {
            var legacy = await ExternalDirectoryTechnicalConnectionTests.Connection(db);
            first = legacy.PublicId;
            var legacyConfiguration = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(legacy.ConfigurationJson)!;
            legacyConfiguration["server"] = legacyConfiguration["ldapServer"].Clone();
            legacy.ConfigurationJson = JsonSerializer.Serialize(legacyConfiguration);
            await db.SaveChangesAsync();
            second = (await ExternalDirectoryTechnicalConnectionTests.Connection(db)).PublicId;
        }
        var probe = new ExternalDirectoryTechnicalConnectionTests.Probe();
        async Task<ExternalDirectoryState> State()
        { await using var db = fixture.CreateContext(); return await ExternalDirectoryConfiguration.ReadStateAsync(db, default); }
        async Task Update(Dictionary<string, string?> values)
        {
            await using var db = fixture.CreateContext();
            var service = ExternalDirectoryTechnicalConnectionTests.Configuration(db, probe);
            await service.UpdateAsync(new() { RowVersion = (await service.GetSnapshotAsync()).RowVersion, Values = values });
        }
        TechnicalConnectionConsoleApplicationService Maintenance(SataxisDbContext db, bool administrator = true)
        {
            var actor = administrator ? PartialUpdateSqlFixture.CurrentUser() : new Operator();
            var audit = new ExternalDirectoryTechnicalConnectionTests.Audit();
            return new(db, new ExternalDirectoryTechnicalConnectionTests.Protector(), audit, actor, probe,
                new AccessChangeTaskApplicationService(db, actor, audit: audit));
        }
        async Task<UseCaseResponse> ApplyPendingChange(SataxisDbContext db, long connectionId, UseCaseResponse result, bool expectProbeFailure = false)
        {
            if (result.Status != UseCaseHttpStatus.Ok) return result;
            var work = await db.ExecutionQueueItems.SingleOrDefaultAsync(x => x.JobType == ExecutionQueueTypes.TechnicalCatalogLifecycle
                && x.EntityType == nameof(TechnicalConnection) && x.EntityId == connectionId && x.FinishedAt == null);
            if (work is null)
            {
                Assert.False(expectProbeFailure);
                return result;
            }

            work.Status = ExecutionQueueStatuses.Running;
            work.StartedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            var worker = Maintenance(db);
            var queue = new ExecutionQueueService(db);
            if (expectProbeFailure)
            {
                var previousCalls = probe.Calls;
                var error = await Assert.ThrowsAsync<InvalidOperationException>(() => worker.ApplyModelChangeByInternalTaskIdAsync(work.Id));
                Assert.Equal(previousCalls + 1, probe.Calls);
                db.ChangeTracker.Clear();
                await queue.CompleteByInternalIdAsync(work.Id, new(false, ErrorMessage: error.Message));
                Assert.Equal(ExecutionQueueStatuses.Cancelled, (await queue.CancelByInternalIdAsync(work.Id, "Retirar la propuesta de prueba rechazada por el directorio."))?.Status);
            }
            else
            {
                await worker.ApplyModelChangeByInternalTaskIdAsync(work.Id);
                db.ChangeTracker.Clear();
                await queue.CompleteByInternalIdAsync(work.Id, new(true));
            }
            return result;
        }
        async Task<UseCaseResponse> Credentials(string value, bool administrator = true, bool expectProbeFailure = false)
        {
            await using var db = fixture.CreateContext(); var connection = await db.TechnicalConnections.SingleAsync(x => x.PublicId == first);
            var result = await Maintenance(db, administrator).ReplaceCredentialsAsync(first,
                new() { RowVersion = connection.RowVersion, Values = new() { ["password"] = value } });
            return await ApplyPendingChange(db, connection.Id, result, expectProbeFailure);
        }
        async Task<UseCaseResponse> ConnectionChange(string? server = null, string? status = null, string? name = null)
        {
            await using var db = fixture.CreateContext();
            var connection = await db.TechnicalConnections.Include(x => x.TechnicalPlatform).SingleAsync(x => x.PublicId == first);
            var config = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(
                TechnicalConnectionUpdateConfiguration.Project(connection.Type, connection.ConfigurationJson))!;
            if (server is not null) config["ldapServer"] = JsonSerializer.SerializeToElement(server);
            var result = await Maintenance(db).UpdateAsync(first, new()
            {
                RowVersion = connection.RowVersion, Code = connection.Code, Name = name ?? connection.Name, Type = connection.Type,
                TechnicalPlatformId = connection.TechnicalPlatform!.PublicId, Status = status ?? connection.Status,
                Description = connection.Description, Configuration = JsonSerializer.SerializeToElement(config)
            });
            return await ApplyPendingChange(db, connection.Id, result);
        }
        await Update(new() { [ExternalDirectoryConfiguration.ConnectionKey] = first.ToString(), ["ExternalDirectorySearchBaseDn"] = "DC=prueba,DC=invalid", ["ActiveDirectoryAuthentication"] = "true" });
        Assert.Equal(1, probe.Calls);
        var original = await State();
        await using (var db = fixture.CreateContext()) Assert.True(await new ExternalDirectorySessionValidator(db).IsValidAsync(original.SessionRevision));
        var calls = probe.Calls;
        Assert.Equal(UseCaseHttpStatus.Ok, (await ConnectionChange(name: "Nombre descriptivo nuevo")).Status);
        Assert.Equal(calls, probe.Calls); Assert.Equal(original.SessionRevision, (await State()).SessionRevision);
        Assert.Equal(UseCaseHttpStatus.BadRequest, (await ConnectionChange(status: "Inactive")).Status);
        await using (var db = fixture.CreateContext())
        {
            var connection = await db.TechnicalConnections.SingleAsync(x => x.PublicId == first);
            var lifecycle = new TechnicalCatalogLifecycleService(db, new ExternalDirectoryTechnicalConnectionTests.Audit(),
                new AccessChangeTaskApplicationService(db, PartialUpdateSqlFixture.CurrentUser()),
                new SATAxis.Infrastructure.Batch.AccessImpactPopulationQuery(db));
            Assert.Equal(UseCaseHttpStatus.Conflict, (await lifecycle.DeleteTechnicalConnectionAsync(connection.PublicId,
                operationReason: "Comprobar el bloqueo de la Conexión de autenticación seleccionada.")).Status);
        }
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Credentials("no-autorizada", administrator: false));
        Assert.Equal(UseCaseHttpStatus.Ok, (await Credentials("secreto-nuevo-ficticio")).Status);
        Assert.Equal(original.SessionRevision, (await State()).SessionRevision);
        probe.Fail = true;
        Assert.Equal(UseCaseHttpStatus.Ok, (await Credentials("no-debe-guardarse", expectProbeFailure: true)).Status);
        await Assert.ThrowsAsync<ValidationException>(() => Update(new() { [ExternalDirectoryConfiguration.ConnectionKey] = second.ToString() }));
        Assert.Equal(original, await State());
        await using (var db = fixture.CreateContext())
        {
            var connection = await db.TechnicalConnections.SingleAsync(x => x.PublicId == first);
            var secret = await db.TechnicalConnectionParameters.SingleAsync(x => x.TechnicalConnectionId == connection.Id && x.Key == "password");
            Assert.Equal("protegido:secreto-nuevo-ficticio", secret.Value);
        }
        probe.Fail = false;
        Assert.Equal(UseCaseHttpStatus.Ok, (await ConnectionChange(server: "dc-nuevo.prueba.invalid")).Status);
        await using (var db = fixture.CreateContext())
        {
            using var configuration = JsonDocument.Parse((await db.TechnicalConnections.SingleAsync(x => x.PublicId == first)).ConfigurationJson);
            Assert.False(configuration.RootElement.TryGetProperty("server", out _));
            Assert.Equal("dc-nuevo.prueba.invalid", configuration.RootElement.GetProperty("ldapServer").GetString());
        }
        var afterTechnicalChange = await State();
        Assert.NotEqual(original.SessionRevision, afterTechnicalChange.SessionRevision);
        await using (var db = fixture.CreateContext()) Assert.False(await new ExternalDirectorySessionValidator(db).IsValidAsync(original.SessionRevision));
        await Update(new() { [ExternalDirectoryConfiguration.ConnectionKey] = second.ToString() });
        var afterSwitch = await State(); Assert.NotEqual(afterTechnicalChange.SessionRevision, afterSwitch.SessionRevision);
        await Update(new() { ["ExternalDirectorySearchBaseDn"] = "OU=Usuarios,DC=prueba,DC=invalid" });
        Assert.NotEqual(afterSwitch.SessionRevision, (await State()).SessionRevision);
        calls = probe.Calls; probe.Fail = true;
        await Update(new() { ["ActiveDirectoryAuthentication"] = "false" });
        Assert.Equal(calls, probe.Calls);
        var disabled = await State(); Assert.False(disabled.Enabled); Assert.Equal(second, disabled.ConnectionId);
        await using (var db = fixture.CreateContext()) Assert.False(await new ExternalDirectorySessionValidator(db).IsValidAsync(disabled.SessionRevision));
        await Assert.ThrowsAsync<ValidationException>(() => Update(new() { ["ActiveDirectoryAuthentication"] = "true" }));
        probe.Fail = false; await Update(new() { ["ActiveDirectoryAuthentication"] = "true" });
        await using (var db = fixture.CreateContext()) Assert.False(await new ExternalDirectorySessionValidator(db).IsValidAsync(original.SessionRevision));
        await Update(new() { ["ActiveDirectoryAuthentication"] = "false", [ExternalDirectoryConfiguration.ConnectionKey] = "" });
        Assert.Null((await State()).ConnectionId);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SqlCoordinationPausesAdLoginKeepsInternalLoginAndDoesNotRetainQueueProgressLocks()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var passwordHasher = new Pbkdf2PasswordHasher();
        Guid connectionId;
        long queueId;
        await using (var db = fixture.CreateContext())
        {
            var connection = await ExternalDirectoryTechnicalConnectionTests.Connection(db); connectionId = connection.PublicId;
            var user = new SysUser { Username = "local", Email = "local@prueba.invalid", PasswordHash = passwordHasher.HashPassword("ficticia"), UserType = SysUserTypes.Internal };
            var role = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Administrador" };
            var queue = new ExecutionQueueItem { EntityType = nameof(TechnicalConnection), EntityId = connection.Id, JobType = "Prueba", Status = ExecutionQueueStatuses.Running, OperationType = "Read" };
            db.AddRange(user, role, queue); await db.SaveChangesAsync(); queueId = queue.Id;
            db.Add(new SysUserRole { SysUserId = user.Id, SysRoleId = role.Id });
            db.SystemParameters.AddRange(new SystemParameter { Key = "ActiveDirectoryAuthentication", Value = "true" },
                new SystemParameter { Key = ExternalDirectoryConfiguration.ConnectionKey, Value = connectionId.ToString() });
            await db.SaveChangesAsync();
        }
        await using (var writer = fixture.CreateContext())
        await using (await ExternalDirectoryChangeLock.AcquireAsync(writer, true, default))
        {
            await using var reader = fixture.CreateContext();
            var auth = new AuthService(reader, passwordHasher, new JwtTokenFactory(Options.Create(new JwtOptions { Secret = new string('k', 64), Issuer = "prueba", Audience = "prueba" })),
                PartialUpdateSqlFixture.CurrentUser(), new ExternalDirectoryTechnicalConnectionTests.Audit(), new NeverDirectory(), new ConfigurationBuilder().Build());
            Assert.Equal("local", (await auth.LoginAsync(new("local", "ficticia"))).SysUser.Username);
            var error = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => auth.LoginAsync(new("externo", "ficticia")));
            Assert.Contains("mientras se actualiza", error.Message);
        }
        await using (var reader = fixture.CreateContext())
        await using (await ExternalDirectoryChangeLock.AcquireAsync(reader, false, default))
            await ExternalDirectoryChangeLock.EnsureHeldAsync(reader, false, default);
        await using var business = fixture.CreateContext();
        await business.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var transaction = await business.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(business, default);
            var connection = await business.TechnicalConnections.SingleAsync(x => x.PublicId == connectionId);
            Assert.False(await ConsoleUpdateExecution.HasPendingDeletionAsync(business, nameof(TechnicalConnection), connection.Id, default));
            Assert.False(await ConnectorConfigurationMaintenance.HasRunningWorkAsync(business, connection.Id, null, default));
            await using var worker = fixture.CreateContext();
            var item = await worker.ExecutionQueueItems.SingleAsync(x => x.Id == queueId);
            item.ProgressPercent = 25; item.LastHeartbeatAt = DateTimeOffset.UtcNow; item.LastProgressAt = DateTimeOffset.UtcNow;
            await worker.SaveChangesAsync().WaitAsync(TimeSpan.FromSeconds(3));
            item.OperationType = ExecutionOperationTypes.Delete; item.Status = ExecutionQueueStatuses.Queued;
            await worker.SaveChangesAsync().WaitAsync(TimeSpan.FromSeconds(3));
            Assert.True(await ConsoleUpdateExecution.HasPendingDeletionAsync(business, nameof(TechnicalConnection), connection.Id, default));
            await transaction.CommitAsync();
        });
    }

    private sealed class NeverDirectory : IExternalDirectoryAuthenticator
    {
        public Task<ExternalDirectoryLoginResult> AuthenticateAsync(string login, string password, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("El bloqueo debe impedir llegar al directorio.");
    }
    private sealed class Operator : ICurrentSysUserService
    {
        public Guid? SysUserPublicId => null; public string Username => "operador";
        public IReadOnlyList<string> Roles => [SysRoleCodes.ConnectorOperator];
        public string IpAddress => ""; public string UserAgent => ""; public string CorrelationId => "";
        public string RequestPath => ""; public string HttpMethod => "PUT";
    }
}
