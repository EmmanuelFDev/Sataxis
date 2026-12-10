using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed partial class TestDataScenarioIntegrationTests
{
    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public Task AccountIdentityEditingPreservesConnectionsAndHistoryButAllowsUnboundCorrectionsSql()
        => WithAccessImpactSqlFixtureAsync(async fixture =>
        {
            await fixture.TestData.LoadAsync("Edición de identidad de Cuenta en SQL aislado");
            var db = fixture.Db;
            // Este caso prueba la integridad de la identidad bajo una edición inmediata.
            var policy = await db.ActionGovernancePolicies
                .SingleOrDefaultAsync(x => x.EntityType == nameof(Account) && x.Status == GovernancePolicyStatuses.Active
                    && (x.OperationType == ExecutionOperationTypes.UpdateAttributes
                        || x.Operations.Any(operation => operation.OperationType == ExecutionOperationTypes.UpdateAttributes)));
            if (policy is null)
            {
                policy = new ActionGovernancePolicy
                {
                    Code = "IDENTITY_EDIT_ATTRIBUTES_IMMEDIATE", Name = "Edición inmediata de identidad para prueba de integridad",
                    EntityType = nameof(Account), OperationType = ExecutionOperationTypes.UpdateAttributes,
                    Status = GovernancePolicyStatuses.Active
                };
                db.ActionGovernancePolicies.Add(policy);
            }
            policy.ExecutionMode = ActionExecutionModes.Immediate;
            policy.RequiredApprovalCount = 0;
            policy.Flows = [];
            await db.SaveChangesAsync();
            var technicalConnection = await db.TechnicalConnections.AsNoTracking().FirstAsync(x => !x.IsDeleted);
            var person = new Person { EmployeeNumber = "IDENTITY-EDIT", FirstName = "Persona", LastName = "Identidad aislada" };
            db.Persons.Add(person);
            await db.SaveChangesAsync();
            var accounts = Enumerable.Range(1, 3).Select(index => new Account
            {
                PersonId = person.Id, Username = "IDENTITY-EDIT-" + index, Domain = "ORIGINAL",
                TechnicalPlatformId = technicalConnection.TechnicalPlatformId, AccountType = "Named"
            }).ToArray();
            db.Accounts.AddRange(accounts);
            await db.SaveChangesAsync();
            var connection = new AccountTechnicalConnection
            { ConnectorId = await db.Connectors.Where(x => x.TechnicalConnectionId == technicalConnection.Id && !x.IsDeleted).Select(x => x.Id).FirstAsync(),
                AccountId = accounts[0].Id, TechnicalConnectionId = technicalConnection.Id,
                ExternalAccountId = "IDENTITY-EXTERNAL", ExternalAccountIdType = "Username",
                ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.NaturalKeyVerified,
                ResolutionEvidenceJson = "{\"origen\":\"precondicion-simulada\"}"
            };
            var history = new AccessRemediationTask
            {
                TaskNumber = "IDENTITY-EDIT-HISTORY", AccountId = accounts[1].Id, PersonId = person.Id,
                Status = AccessRemediationStatuses.Closed, IsDeleted = true, DeletedAt = DateTimeOffset.UtcNow,
                ResultSummary = "Historia que conserva su Cuenta original"
            };
            db.AddRange(connection, history);
            await db.SaveChangesAsync();
            var queueCount = await db.ExecutionQueueItems.CountAsync();
            var service = new ApplicationConnectorAccountRecipientAccessService(db, new EffectiveAccessCalculationService(db),
                new AccessGovernancePolicyService(db), new NullAuditWriter());
            PutAccountRequest Change(Account original, string username, string domain, bool privileged = true)
                => new() { RowVersion = original.RowVersion, Username = username, Domain = domain,
                IsPrivileged = privileged, Notes = "Notas del escenario", Status = original.Status,
                OperationReason = "Corrección solicitada" };
            Assert.Equal(UseCaseHttpStatus.Conflict, (await service.UpdateAccountByInternalIdsAsync(person.Id, accounts[0].Id,
                Change(accounts[0], "OTRA-IDENTIDAD", "OTRO"))).Status);
            db.ChangeTracker.Clear();
            var stored = await db.Accounts.SingleAsync(x => x.Id == accounts[0].Id);
            Assert.Equal(accounts[0].Username, stored.Username);
            Assert.Equal("ORIGINAL", stored.Domain);
            Assert.False(stored.IsPrivileged);
            Assert.Equal(UseCaseHttpStatus.Ok, (await service.UpdateAccountByInternalIdsAsync(person.Id, stored.Id,
                Change(stored, stored.Username, stored.Domain!))).Status);
            db.ChangeTracker.Clear();
            stored = await db.Accounts.AsNoTracking().SingleAsync(x => x.Id == stored.Id);
            Assert.True(stored.IsPrivileged);
            Assert.Equal("Notas del escenario", stored.Notes);
            var preserved = await db.AccountTechnicalConnections.SingleAsync(x => x.Id == connection.Id);
            Assert.Equal("IDENTITY-EXTERNAL", preserved.ExternalAccountId);
            Assert.Equal(connection.ResolutionEvidenceJson, preserved.ResolutionEvidenceJson);
            preserved.IsDeleted = true;
            preserved.DeletedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync();
            // Eliminar lógicamente la conexión no habilita reinterpretar su identidad histórica.
            Assert.Equal(UseCaseHttpStatus.Conflict, (await service.UpdateAccountByInternalIdsAsync(person.Id, stored.Id,
                Change(stored, stored.Username, "OTRO"))).Status);
            Assert.Equal(UseCaseHttpStatus.Conflict, (await service.UpdateAccountByInternalIdsAsync(person.Id, accounts[1].Id,
                Change(accounts[1], "OTRA-IDENTIDAD-HISTORICA", "ORIGINAL"))).Status);
            Assert.Equal(UseCaseHttpStatus.Ok, (await service.UpdateAccountByInternalIdsAsync(person.Id, accounts[2].Id,
                Change(accounts[2], "IDENTITY-CORRECTED", "NUEVO"))).Status);
            db.ChangeTracker.Clear();
            var corrected = await db.Accounts.AsNoTracking().SingleAsync(x => x.Id == accounts[2].Id);
            Assert.Equal("IDENTITY-CORRECTED", corrected.Username);
            Assert.Equal("IDENTITY-CORRECTED", corrected.NormalizedUsername);
            Assert.Equal("NUEVO", corrected.Domain);
            Assert.Equal(queueCount, await db.ExecutionQueueItems.CountAsync());
            Assert.False(await db.AccountTechnicalConnections.IgnoreQueryFilters().AnyAsync(x => x.AccountId == corrected.Id));
            Assert.Equal("Historia que conserva su Cuenta original", await db.AccessRemediationTasks.IgnoreQueryFilters()
                .Where(x => x.Id == history.Id).Select(x => x.ResultSummary).SingleAsync());
        });
}
