using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class TestDataScenarioIntegrationTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task RecipientSelectionRejectsStaleAuthorityAndRollsBackWithItsAuditSql()
        => WithAccessImpactSqlFixtureAsync(async fixture =>
        {
            await fixture.TestData.LoadAsync("Integridad de selección de receptor sin acceso externo");
            var db = fixture.Db;
            var previous = await db.Accounts.SingleAsync(x => x.Username == "talvarez_pr1" && x.Source == "Active Directory");
            var link = await RecipientWithExpectedPermissionAsync(db, previous);
            link.Status = "Inactive"; link.IsDeleted = true; link.DeletedAt = DateTimeOffset.UtcNow;
            var selected = new Account { PersonId = previous.PersonId, TechnicalPlatformId = previous.TechnicalPlatformId,
                Username = "cuenta-prueba-integridad", AccountType = "Named", Source = "Manual SATAxis", Status = "Active" };
            selected.NormalizeUsername(); db.Add(selected); await db.SaveChangesAsync();
            db.Add(new AccountTechnicalConnection { AccountId = selected.Id, ConnectorId = link.BusinessApplicationConnector.ConnectorId,
                TechnicalConnectionId = link.AccountTechnicalConnection.TechnicalConnectionId });
            await db.SaveChangesAsync();
            var deviation = new AccessDeviation { DeviationNumber = "PRUEBA-RECEPTOR-INTEGRIDAD",
                DeviationType = AccessDeviationTypes.MissingRecipientAccount, Status = AccessDeviationStatuses.Open,
                Severity = "Medium", PersonId = previous.PersonId, TechnicalPlatformId = previous.TechnicalPlatformId,
                BusinessApplicationId = link.BusinessApplicationConnector.BusinessApplicationId,
                BusinessApplicationConnectorId = link.BusinessApplicationConnectorId, Description = "Selección aislada" };
            db.Add(deviation); await db.SaveChangesAsync();
            await ConfigureImmediateAccountRecipientsAsync(db, selected.Id);
            var request = new ResolveRecipientAccountDeviationRequest(selected.PublicId, "Elegir receptor exacto") { RowVersion = deviation.RowVersion.ToArray() };
            var queueCount = await db.ExecutionQueueItems.CountAsync();
            var audit = new RecipientCommandFailingAudit();
            var service = new ApplicationConnectorAccountRecipientAccessService(db, new EffectiveAccessCalculationService(db),
                new AccessGovernancePolicyService(db), audit);
            var response = await service.ResolveRecipientAccountDeviationAsync(deviation.PublicId, request);
            Assert.True(audit.Called);
            Assert.Equal(UseCaseHttpStatus.Conflict, response.Status);
            db.ChangeTracker.Clear();
            Assert.Single(await db.AccountTechnicalConnections.Where(x => x.AccountId == selected.Id).ToArrayAsync());
            Assert.Equal(queueCount, await db.ExecutionQueueItems.CountAsync());
            Assert.Equal(AccessDeviationStatuses.Open, (await db.AccessDeviations.SingleAsync(x => x.Id == deviation.Id)).Status);

            // Simula otra escritura persistida, manteniendo deliberadamente la copia EF antigua.
            selected = await db.Accounts.SingleAsync(x => x.Id == selected.Id);
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE sataxis.Account SET Notes=N'Escritura concurrente' WHERE Id={selected.Id}");
            audit.Called = false;
            response = await service.ResolveRecipientAccountDeviationAsync(deviation.PublicId, request);
            Assert.Equal(UseCaseHttpStatus.Conflict, response.Status);
            Assert.False(audit.Called);
            db.ChangeTracker.Clear();
            Assert.Single(await db.AccountTechnicalConnections.Where(x => x.AccountId == selected.Id).ToArrayAsync());
            Assert.Equal(queueCount, await db.ExecutionQueueItems.CountAsync());
            Assert.Equal(AccessDeviationStatuses.Open, (await db.AccessDeviations.SingleAsync(x => x.Id == deviation.Id)).Status);
        });

    private sealed class RecipientCommandFailingAudit : IAuditWriter
    {
        public bool Called { get; set; }
        public Task WriteAsync(string action, string targetEntityType, Guid? targetEntityPublicId, object? oldValues = null,
            object? newValues = null, string result = "Success", string justification = "", CancellationToken cancellationToken = default,
            string? module = null, string? category = null, string? severity = null, string? eventType = null, string? message = null,
            string? errorCode = null, string? source = null, Guid? sysUserPublicIdOverride = null, string? usernameOverride = null)
        {
            Called = true;
            throw new InvalidOperationException("Fallo de auditoría simulado en la selección del receptor.");
        }
    }

    // Estos casos prueban integridad/selección inmediata; los nuevos casos SQL prueban la aprobación.
    private static async Task ConfigureImmediateAccountCreationAsync(SATAxis.Infrastructure.Data.SataxisDbContext db)
    {
        foreach (var operation in new[] { ExecutionOperationTypes.Create, ExecutionOperationTypes.AssignRelation, ExecutionOperationTypes.UpdateAttributes })
        {
            var policy = await db.ActionGovernancePolicies.SingleOrDefaultAsync(x => x.EntityType == nameof(Account)
                && x.OperationType == operation && x.Status == "Active");
            if (policy is null)
            {
                policy = new() { Code = "CREATION_IMMEDIATE_TEST_" + operation, Name = "Alta inmediata para prueba de integridad",
                    EntityType = nameof(Account), OperationType = operation, Status = "Active" };
                db.ActionGovernancePolicies.Add(policy);
            }
            policy.ExecutionMode = ActionExecutionModes.Immediate; policy.RequiredApprovalCount = 0; policy.ApprovalLevels = [];
        }
        await db.SaveChangesAsync();
    }

    private static async Task ConfigureImmediateAccountRecipientsAsync(SATAxis.Infrastructure.Data.SataxisDbContext db, long accountId)
    {
        var policy = await db.ActionGovernancePolicies.SingleOrDefaultAsync(x => x.EntityType == nameof(Account)
            && x.OperationType == ExecutionOperationTypes.UpdateConnectors && x.Status == "Active");
        if (policy is null)
        {
            policy = new() { Code = "RECIPIENT_CONNECTORS_IMMEDIATE_TEST", Name = "Selección inmediata para prueba de integridad",
                EntityType = nameof(Account), OperationType = ExecutionOperationTypes.UpdateConnectors, Status = "Active" };
            db.ActionGovernancePolicies.Add(policy);
        }
        policy.ExecutionMode = ActionExecutionModes.Immediate; policy.RequiredApprovalCount = 0; policy.ApprovalLevels = [];
        if (db.Database.IsInMemory())
        {
            var account = await db.Accounts.SingleAsync(x => x.Id == accountId);
            if (account.RowVersion.Length == 0) account.RowVersion = SATAxis.Application.Common.LogicalResourceVersion.Encode(1);
        }
        await db.SaveChangesAsync();
    }
}
