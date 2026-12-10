using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Configuration;
using SATAxis.Application.Operations;
using SATAxis.Application.AccountDiscovery;
using SATAxis.Infrastructure.AccountDiscovery;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class EnterpriseConfigurationPartialUpdateSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task LogicalAccountRecipientPolicyRegistersDefaultsAndValidatesUpdates()
    {
        await using var fixture = new PartialUpdateSqlFixture
        {
            ConfigureServices = services => services.AddScoped<IAccessDeviationQueryService>(provider =>
                new AccessDeviationQueryService(provider.GetRequiredService<SataxisDbContext>(), null!))
        };
        await fixture.InitializeAsync();
        var demo = DispatchProxy.Create<IDemoDataService, DemoProxy>();
        EnterpriseConfigurationService Service(SataxisDbContext db) => new(db, new ExecutionQueueService(db), demo,
            null!, PartialUpdateSqlFixture.Audit(db), new TestProtector());
        await using var originalDb = fixture.CreateContext();
        var eligible = new SysUser { Username = "pruebas.resolver", Email = "resolver@example.invalid", IsActive = true };
        var ineligible = new SysUser { Username = "pruebas.consultar", Email = "consultar@example.invalid", IsActive = true };
        var role = new SysRole { Code = SysRoleCodes.Remediator, Name = "Remediación", IsActive = true };
        originalDb.AddRange(eligible, ineligible, role);
        await originalDb.SaveChangesAsync();
        originalDb.SysUserRoles.Add(new SysUserRole { SysUserId = eligible.Id, SysRoleId = role.Id });
        await originalDb.SaveChangesAsync();
        await fixture.StartAsync(provider =>
        {
            var db = provider.GetRequiredService<SataxisDbContext>();
            return new AccessDeviationsController(null!, null!, null!, new CrudService<AccessDeviation>(db, PartialUpdateSqlFixture.Audit(db)), null!);
        });
        var route = $"/api/accessdeviations/recipientusers?search=pruebas&pageSize=1&selectedUserId={ineligible.PublicId:D}";
        Assert.Equal(HttpStatusCode.Unauthorized, (await fixture.Client.GetAsync(route)).StatusCode);
        fixture.SetRole(SysRoleCodes.ReadOnlyUser);
        Assert.Equal(HttpStatusCode.Forbidden, (await fixture.Client.GetAsync(route)).StatusCode);
        fixture.SetRole(SysRoleCodes.IamAdministrator);
        var options = (await fixture.Client.GetFromJsonAsync<LogicalAccountRecipientUserOptions>(route))!;
        Assert.Equal(eligible.PublicId, Assert.Single(options.Users.Items).Id);
        Assert.Equal(1, options.Users.Total);
        Assert.Equal(ineligible.PublicId, options.Selected!.Id);
        Assert.False(options.Selected.Eligible);
        var original = await Service(originalDb).GetSnapshotAsync();
        Assert.Equal(LogicalAccountRecipientPolicy.DefaultPrimary.ToString(), original.Settings[LogicalAccountRecipientPolicy.PrimaryKey].Value);
        Assert.Equal(LogicalAccountRecipientPolicy.DefaultFallback.ToString(), original.Settings[LogicalAccountRecipientPolicy.FallbackKey].Value);
        Assert.Equal(LogicalAccountRecipientPolicy.AssignIncident, original.Settings[LogicalAccountRecipientPolicy.ActionKey].Value);
        Assert.Equal(LogicalAccountRecipientPolicy.ExplicitLink, original.Settings[LogicalAccountRecipientPolicy.ExistingLinkKey].Value);

        async Task Update(string primary, string fallback, string action = LogicalAccountRecipientPolicy.AttemptAutomatic,
            string linkMode = LogicalAccountRecipientPolicy.ExplicitLink)
        {
            await using var db = fixture.CreateContext();
            await Service(db).UpdateAsync(new()
            {
                RowVersion = original.RowVersion,
                Values = new Dictionary<string, string?>
                {
                    [LogicalAccountRecipientPolicy.PrimaryKey] = primary,
                    [LogicalAccountRecipientPolicy.FallbackKey] = fallback,
                    [LogicalAccountRecipientPolicy.ActionKey] = action,
                    [LogicalAccountRecipientPolicy.ExistingLinkKey] = linkMode
                }
            });
        }

        await Assert.ThrowsAsync<System.ComponentModel.DataAnnotations.ValidationException>(() => Update("ApplicationFunctionalOwner", "UsuarioGeneral"));
        await Assert.ThrowsAsync<System.ComponentModel.DataAnnotations.ValidationException>(() =>
            Update("ApplicationFunctionalOwner", "ConnectorTechnicalOwner", "AlwaysCreate"));
        await Assert.ThrowsAsync<System.ComponentModel.DataAnnotations.ValidationException>(() =>
            Update("ApplicationFunctionalOwner", "ConnectorTechnicalOwner", linkMode: "UsePlatform"));
        await Assert.ThrowsAsync<System.ComponentModel.DataAnnotations.ValidationException>(() =>
            Update($"User:{ineligible.PublicId:D}", "ConnectorTechnicalOwner"));
        await using (var check = fixture.CreateContext())
            Assert.False(await check.SystemParameters.AnyAsync(row => row.Key.StartsWith("LogicalAccountResolution.")));
        await Update($"user:{eligible.PublicId:D}", "ConnectorTechnicalOwner");
        await Assert.ThrowsAsync<ResourceVersionConflictException>(() => Update("ApplicationTechnicalOwner", "PlatformTechnicalOwner"));
        await using var verify = fixture.CreateContext();
        var current = await Service(verify).GetSnapshotAsync();
        Assert.Equal($"User:{eligible.PublicId:D}", current.Settings[LogicalAccountRecipientPolicy.PrimaryKey].Value);
        Assert.Equal("ConnectorTechnicalOwner", current.Settings[LogicalAccountRecipientPolicy.FallbackKey].Value);
        Assert.Equal(LogicalAccountRecipientPolicy.AttemptAutomatic, current.Settings[LogicalAccountRecipientPolicy.ActionKey].Value);
        Assert.Equal(LogicalAccountRecipientPolicy.ExplicitLink, current.Settings[LogicalAccountRecipientPolicy.ExistingLinkKey].Value);
        Assert.Single(await verify.AuditLogs.ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ChangingReasonModeDoesNotRequireAReasonForConfigurationStorage()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var demo = DispatchProxy.Create<IDemoDataService, DemoProxy>();
        EnterpriseConfigurationService Service(SataxisDbContext db) => new(db, new ExecutionQueueService(db), demo,
            null!, PartialUpdateSqlFixture.Audit(db), new TestProtector());
        await using (var db = fixture.CreateContext())
        {
            var service = Service(db);
            var original = await service.GetSnapshotAsync();
            Assert.Equal("Optional", original.Settings[GovernanceParameterKeys.OperationReasonMode].Value);
            await service.UpdateAsync(new() { RowVersion = original.RowVersion,
                Values = new Dictionary<string, string?> { [GovernanceParameterKeys.OperationReasonMode] = "Required" } });
        }
        await using (var db = fixture.CreateContext())
        {
            var service = Service(db); var before = await service.GetSnapshotAsync();
            Assert.Equal("Required", before.Settings[GovernanceParameterKeys.OperationReasonMode].Value);
            await service.UpdateAsync(new() { RowVersion = before.RowVersion,
                Values = new Dictionary<string, string?> { [GovernanceParameterKeys.OperationReasonMode] = "Hidden" } });
        }
        await using (var db = fixture.CreateContext())
        {
            Assert.Equal("Hidden", (await Service(db).GetSnapshotAsync()).Settings[GovernanceParameterKeys.OperationReasonMode].Value);
            var audits = await db.AuditLogs.OrderBy(x => x.Id).ToArrayAsync();
            Assert.Equal(2, audits.Length);
            Assert.Equal("", audits[0].Justification);
            Assert.Equal("", audits[1].Justification);
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task GlobalAccountPolicyIsValidatedAtomicallyAndHasItsOwnRevision()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var demo = DispatchProxy.Create<IDemoDataService, DemoProxy>();
        EnterpriseConfigurationService Service(SataxisDbContext db) => new(db, new ExecutionQueueService(db), demo,
            null!, PartialUpdateSqlFixture.Audit(db), new TestProtector(),
            new AccountNamePolicyValidator(typeof(SATAxis.Worker.ExecutionQueueWorker).Assembly.Location));
        async Task Update(Dictionary<string, string?> values)
        {
            await using var db = fixture.CreateContext();
            await Service(db).UpdateAsync(new() { RowVersion = (await Service(db).GetSnapshotAsync()).RowVersion, Values = values });
        }
        async Task<AccountPolicyView> Policy()
        {
            await using var db = fixture.CreateContext();
            return await new AccountPolicyService(db, null!).ReadAsync(null);
        }
        Assert.Equal("GlobalAbsent", (await Policy()).Source);
        var expression = " {{MainAccountName}} ";
        await Update(new() { [AccountNamePolicyResolver.GlobalExpressionKey] = expression,
            [AccountNamePolicyResolver.GlobalCaseSensitiveKey] = "true" });
        var first = await Policy();
        Assert.Equal(expression, first.Policy!.Expression); Assert.True(first.Policy.CaseSensitive);
        Assert.Equal(["MainAccountName"], first.RequiredVariables);
        await Update(new() { ["SessionTimeoutMinutes"] = "600" });
        Assert.Equal(first.Revision, (await Policy()).Revision);
        await Assert.ThrowsAsync<System.ComponentModel.DataAnnotations.ValidationException>(() => Update(new()
        {
            [AccountNamePolicyResolver.GlobalExpressionKey] = "{{Regex(\"[\")}}{{FirstName}}",
            ["SessionTimeoutMinutes"] = "700"
        }));
        Assert.Equal(first.Revision, (await Policy()).Revision);
        await using (var verify = fixture.CreateContext())
            Assert.Equal("600", (await Service(verify).GetSnapshotAsync()).Settings["SessionTimeoutMinutes"].Value);
        await Update(new() { [AccountNamePolicyResolver.GlobalExpressionKey] = "{{LastName}}" });
        await Update(new() { [AccountNamePolicyResolver.GlobalExpressionKey] = expression });
        Assert.NotEqual(first.Revision, (await Policy()).Revision);
        await Update(new() { [AccountNamePolicyResolver.GlobalExpressionKey] = "" });
        Assert.Equal("GlobalAbsent", (await Policy()).Source);
    }

    [Fact]
    public async Task MissingDispatchSettingsUseAutomaticDefaultsWithoutOverwritingAnExplicitValue()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase("enterprise-configuration-defaults-" + Guid.NewGuid().ToString("N"))
            .Options;
        await using var db = new SataxisDbContext(options);
        await db.Database.EnsureCreatedAsync();
        db.SystemParameters.Add(new SystemParameter
        {
            Key = WorkerDispatchParameterKeys.TechnicalAccessChange,
            Value = WorkerDispatchModes.Manual,
            ValueType = "String",
            Group = "Governance"
        });
        db.SystemParameters.Add(new SystemParameter
        {
            Key = "AuditLogRetentionDays",
            Value = "365",
            ValueType = "Number",
            Group = "Audit"
        });
        await db.SaveChangesAsync();

        var demo = DispatchProxy.Create<IDemoDataService, DemoProxy>();
        var service = new EnterpriseConfigurationService(
            db,
            new ExecutionQueueService(db),
            demo,
            null!,
            null!,
            new TestProtector());

        var snapshot = await service.GetSnapshotAsync();

        Assert.Equal(WorkerDispatchModes.Manual,
            snapshot.Settings[WorkerDispatchParameterKeys.TechnicalAccessChange].Value);
        Assert.Equal(WorkerDispatchModes.AutomaticAfterApproval,
            snapshot.Settings[WorkerDispatchParameterKeys.AccessModelChange].Value);
        Assert.DoesNotContain("AuditLogRetentionDays", snapshot.Settings.Keys);
        Assert.DoesNotContain("EvidenceRetentionDays", snapshot.Settings.Keys);
        Assert.DoesNotContain("WorkerLogRetentionDays", snapshot.Settings.Keys);
        Assert.DoesNotContain("WorkerLogRetentionMode", snapshot.Settings.Keys);
        Assert.DoesNotContain("WorkerLogExportEnabled", snapshot.Settings.Keys);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task KeyAuthorityAtomicityVersionsAndSecretRetention()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var protector = new TestProtector();
        var demo = DispatchProxy.Create<IDemoDataService, DemoProxy>();
        var storedSecret = protector.Protect("secreto-ficticio-de-prueba");
        await using (var db = fixture.CreateContext())
        {
            db.SystemParameters.AddRange(new SystemParameter { Key = SystemTimeZoneParameter.Key, Value = "UTC" },
                new SystemParameter { Key = "MailSmtpPassword", Value = storedSecret, IsSensitive = true },
                new SystemParameter { Key = "SessionTimeoutMinutes", Value = "480" });
            await db.SaveChangesAsync();
        }
        EnterpriseConfigurationService Service(SataxisDbContext db, IAuditWriter? audit = null) => new(db,
            new ExecutionQueueService(db), demo, null!, audit ?? PartialUpdateSqlFixture.Audit(db), protector);
        await fixture.StartAsync(provider => new EnterpriseConfigurationController(Service(provider.GetRequiredService<SataxisDbContext>()), demo));
        const string route = "/api/configuration/settings/update";
        Assert.Equal(HttpStatusCode.Unauthorized, await fixture.SendAsync(HttpMethod.Post, route, "{}"));
        fixture.SetRole("Lectura");
        Assert.Equal(HttpStatusCode.Forbidden, await fixture.SendAsync(HttpMethod.Post, route, "{}"));
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        var original = await Snapshot();
        Assert.Equal(string.Empty, original.Settings["MailSmtpPassword"].Value);
        Assert.True(original.Settings["MailSmtpPassword"].HasValue);
        foreach (var invalid in new[] { "{\"values\":{}}", "{\"rowVersion\":\"AAAAAAAAAAA=\"}" })
            Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Post, route, invalid));
        foreach (var values in new Dictionary<string, string?>[] {
            new(), new() { ["ClaveInventada"] = "x" }, new() { [SystemTimeZoneParameter.Key] = "UTC" },
            new() { ["SessionTimeoutMinutes"] = null }, new() { ["SessionTimeoutMinutes"] = "0" },
            new() { ["AllowInternalUsers"] = "false", ["AllowExternalUsers"] = "false" },
            new() { ["MailEnabled"] = "true", ["MailSmtpHost"] = "" } })
            Assert.Equal(HttpStatusCode.BadRequest, await Send(original, values));
        var duplicate = "{\"rowVersion\":\"" + Convert.ToBase64String(original.RowVersion)
            + "\",\"values\":{\"SessionTimeoutMinutes\":\"500\",\"SESSIONTIMEOUTMINUTES\":\"600\"}}";
        Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Post, route, duplicate));
        Assert.Equal(original.RowVersion, (await Snapshot()).RowVersion);
        Assert.Equal(HttpStatusCode.OK, await Send(original, new() { ["SessionTimeoutMinutes"] = " 480 " }));
        Assert.Equal(original.RowVersion, (await Snapshot()).RowVersion);
        await using (var db = fixture.CreateContext()) Assert.Empty(await db.AuditLogs.ToListAsync());
        Assert.Equal(HttpStatusCode.OK, await Send(original, new() { ["SessionTimeoutMinutes"] = "600" }));
        var saved = await Snapshot();
        Assert.NotEqual(original.RowVersion, saved.RowVersion);
        Assert.Equal("600", saved.Settings["SessionTimeoutMinutes"].Value);
        Assert.Equal(HttpStatusCode.Conflict, await Send(original, new() { ["MailFromName"] = "Obsoleto" }));
        Assert.Equal(HttpStatusCode.OK, await Send(saved, new() { ["MailSmtpPassword"] = "secreto-ficticio-de-prueba" }));
        Assert.Equal(saved.RowVersion, (await Snapshot()).RowVersion);
        Assert.Equal(HttpStatusCode.OK, await Send(saved, new() { ["MailSmtpPassword"] = "secreto-ficticio-nuevo" }));
        var secretChanged = await Snapshot();
        Assert.NotEqual(saved.RowVersion, secretChanged.RowVersion);
        Assert.DoesNotContain("secreto-ficticio", JsonSerializer.Serialize(secretChanged));
        await using (var db = fixture.CreateContext())
        {
            Assert.Equal(2, await db.AuditLogs.CountAsync());
            var audit = JsonSerializer.Serialize(await db.AuditLogs.ToListAsync());
            Assert.DoesNotContain("secreto-ficticio", audit);
            Assert.DoesNotContain(storedSecret, audit);
            Assert.Contains("RequestedProperties", audit);
            Assert.Contains("ChangedProperties", audit);
            Assert.Empty(await db.ExecutionQueueItems.ToListAsync());
            await Assert.ThrowsAsync<InvalidOperationException>(() => Service(db, new FailingAudit()).UpdateAsync(new()
                { RowVersion = secretChanged.RowVersion, Values = new Dictionary<string, string?> { ["SessionTimeoutMinutes"] = "700" } }));
        }
        Assert.Equal(secretChanged.RowVersion, (await Snapshot()).RowVersion);
        Assert.Equal("600", (await Snapshot()).Settings["SessionTimeoutMinutes"].Value);
        // Una baja lógica también invalida la edición; nunca vuelve a una versión previa del agregado.
        await using (var db = fixture.CreateContext())
        {
            db.SystemParameters.Remove(await db.SystemParameters.SingleAsync(row => row.Key == "SessionTimeoutMinutes"));
            await db.SaveChangesAsync();
        }
        var afterDeletion = await Snapshot();
        Assert.NotEqual(secretChanged.RowVersion, afterDeletion.RowVersion);
        Assert.Equal(HttpStatusCode.Conflict, await Send(secretChanged, new() { ["MailFromName"] = "Obsoleto" }));

        async Task<EnterpriseConfigurationSnapshotDto> Snapshot() => (await fixture.Client.GetFromJsonAsync<EnterpriseConfigurationSnapshotDto>("/api/configuration"))!;
        Task<HttpStatusCode> Send(EnterpriseConfigurationSnapshotDto baseline, Dictionary<string, string?> values)
            => fixture.SendAsync(HttpMethod.Post, route, JsonSerializer.Serialize(new { rowVersion = baseline.RowVersion, values, comment = "Prueba aislada" }));
    }

    private class DemoProxy : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
            => targetMethod?.Name == nameof(IDemoDataService.GetStatusAsync)
                ? Task.FromResult(new DemoDataStatusDto(false, false, "NotLoaded", 0, null, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0))
                : throw new InvalidOperationException("Esta prueba no puede ejecutar operaciones del escenario.");
    }
    // Protección ficticia y explícita: el caso valida retención/no exposición, no criptografía.
    private sealed class TestProtector : IConfigurationSecretProtector
    {
        public bool IsProtected(string? value) => value?.StartsWith("prueba:", StringComparison.Ordinal) == true;
        public string Protect(string? value) => "prueba:" + Convert.ToBase64String(Encoding.UTF8.GetBytes(value ?? ""));
        public string Unprotect(string? value) => IsProtected(value) ? Encoding.UTF8.GetString(Convert.FromBase64String(value![7..])) : value ?? "";
    }
    private sealed class FailingAudit : IAuditWriter
    {
        public Task WriteAsync(string action, string targetEntityType, Guid? targetEntityPublicId,
            object? oldValues = null, object? newValues = null, string result = "Success", string justification = "",
            CancellationToken cancellationToken = default, string? module = null, string? category = null,
            string? severity = null, string? eventType = null, string? message = null, string? errorCode = null,
            string? source = null, Guid? sysUserPublicIdOverride = null, string? usernameOverride = null)
            => throw new InvalidOperationException("Fallo de auditoría simulado.");
    }
}
