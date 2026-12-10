using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Configuration;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class EnterpriseConfigurationPartialUpdateSqlTests
{
    [Fact]
    public async Task RetentionGlobalReviewExcludesOverridesAndRollsBackIfRegistrationFails()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var demo = DispatchProxy.Create<IDemoDataService, DemoProxy>();
        await using var db = fixture.CreateContext();
        EnterpriseConfigurationService Service(IExecutionQueueService queue) => new(db, queue, demo, null!,
            PartialUpdateSqlFixture.Audit(db), new TestProtector());
        var person = new Person { FirstName = "Persona", LastName = "Revisión", EmployeeNumber = "REVISION" };
        var platform = new TechnicalPlatform { Code = "PL-REV", Name = "Plataforma" };
        var app = new BusinessApplication { Code = "APP-REV", Name = "Aplicación" };
        db.AddRange(person, platform, app); await db.SaveChangesAsync();
        var connection = new TechnicalConnection { Code = "TC-REV", Name = "Conexión", TechnicalPlatformId = platform.Id };
        var account = new Account { Username = "cuenta-revision", PersonId = person.Id, TechnicalPlatformId = platform.Id };
        db.AddRange(connection, account); await db.SaveChangesAsync();
        var inherited = new Connector { Code = "HEREDA", Name = "Hereda", TechnicalConnectionId = connection.Id };
        var explicitKeep = new Connector { Code = "CONSERVA", Name = "Conserva", TechnicalConnectionId = connection.Id,
            OperationalConfigurationJson = "{\"recipientRetentionMode\":\"Keep\"}" };
        db.AddRange(inherited, explicitKeep); await db.SaveChangesAsync();
        foreach (var connector in new[] { inherited, explicitKeep })
        {
            var target = new BusinessApplicationConnector { BusinessApplicationId = app.Id, ConnectorId = connector.Id };
            var relation = new AccountTechnicalConnection { AccountId = account.Id, ConnectorId = connector.Id, TechnicalConnectionId = connection.Id };
            db.AddRange(target, relation); await db.SaveChangesAsync();
            db.ApplicationConnectorAccountRecipients.Add(new() { PersonId = person.Id, BusinessApplicationConnectorId = target.Id, AccountTechnicalConnectionId = relation.Id });
            await db.SaveChangesAsync();
        }
        var service = Service(new ExecutionQueueService(db)); var original = await service.GetSnapshotAsync();
        var kept = await service.UpdateAsync(new() { RowVersion = original.RowVersion,
            Values = new Dictionary<string, string?> { [AccountRecipientRetentionPolicy.ParameterKey] = "Keep" } });
        await Assert.ThrowsAsync<InvalidOperationException>(() => Service(DispatchProxy.Create<IExecutionQueueService, RejectedReviewQueue>()).UpdateAsync(new()
        { RowVersion = kept.RowVersion, ReviewExistingRecipients = true, Values = new Dictionary<string, string?> { [AccountRecipientRetentionPolicy.ParameterKey] = "Retire" } }));
        db.ChangeTracker.Clear();
        Assert.Equal("Keep", (await RecipientRetentionPolicyResolver.ReadDefaultsAsync(db, default)).Mode);
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
        var snapshot = await service.GetSnapshotAsync();
        var saved = await service.UpdateAsync(new() { RowVersion = snapshot.RowVersion, ReviewExistingRecipients = true,
            Values = new Dictionary<string, string?> { [AccountRecipientRetentionPolicy.ParameterKey] = "Retire" } });
        Assert.NotNull(saved.RecipientRetentionReview);
        var work = await db.ExecutionQueueItems.SingleAsync();
        Assert.Equal(new[] { inherited.Id }, RecipientRetentionReviewCheckpoint.Read(work.ResultJson)!.ConnectorIds);
        Assert.Equal(1, RecipientRetentionReviewCheckpoint.Read(work.ResultJson)!.Total);
    }

    private class RejectedReviewQueue : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
            => throw new InvalidOperationException("La cola no admite el registro de esta revisión de prueba.");
    }

    [Fact]
    public async Task RetentionDefaultsHaveReadPermissionAndGlobalChangesValidateAtomically()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var demo = DispatchProxy.Create<IDemoDataService, DemoProxy>();
        EnterpriseConfigurationService Service(SataxisDbContext db) => new(db, new ExecutionQueueService(db), demo,
            null!, PartialUpdateSqlFixture.Audit(db), new TestProtector());
        await fixture.StartAsync(provider => new RecipientRetentionDefaultsController(new RecipientRetentionQueries(provider.GetRequiredService<SataxisDbContext>())));
        const string route = "/api/connectors/recipientretentiondefaults";
        Assert.Equal(HttpStatusCode.Unauthorized, (await fixture.Client.GetAsync(route)).StatusCode);
        fixture.SetRole(SysRoleCodes.ConnectorOperator);
        var defaults = (await fixture.Client.GetFromJsonAsync<RecipientRetentionDefaults>(route))!;
        Assert.True(defaults.IsValid); Assert.Equal("Retire", defaults.Mode);
        await using var db = fixture.CreateContext();
        var service = Service(db); var snapshot = await service.GetSnapshotAsync();
        Assert.Equal("Retire", snapshot.Settings[AccountRecipientRetentionPolicy.ParameterKey].Value);
        foreach (var invalid in new string?[] { null, "", "inherit", "Inherit", "DeleteAccount" })
        {
            var error = await Record.ExceptionAsync(() => service.UpdateAsync(new() { RowVersion = snapshot.RowVersion,
                Values = new Dictionary<string, string?> { [AccountRecipientRetentionPolicy.ParameterKey] = invalid } }));
            Assert.True(error is ValidationException or InvalidOperationException, error?.ToString() ?? "Se aceptó un modo inválido.");
        }
        var kept = await service.UpdateAsync(new() { RowVersion = snapshot.RowVersion,
            Values = new Dictionary<string, string?> { [AccountRecipientRetentionPolicy.ParameterKey] = "Keep" } });
        Assert.Equal("Keep", kept.Settings[AccountRecipientRetentionPolicy.ParameterKey].Value);
        Assert.Null(kept.RecipientRetentionReview);
        var changed = (await fixture.Client.GetFromJsonAsync<RecipientRetentionDefaults>(route))!;
        Assert.Equal("Keep", changed.Mode); Assert.NotEqual(defaults.Version, changed.Version);
        var retired = await service.UpdateAsync(new() { RowVersion = kept.RowVersion, ReviewExistingRecipients = true,
            Values = new Dictionary<string, string?> { [AccountRecipientRetentionPolicy.ParameterKey] = "Retire" } });
        Assert.Null(retired.RecipientRetentionReview); // Sin candidatos no fabricar trabajo vacío.
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
    }
}
