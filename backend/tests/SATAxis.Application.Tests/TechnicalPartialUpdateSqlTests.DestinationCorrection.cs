using Microsoft.EntityFrameworkCore;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed partial class TechnicalPartialUpdateSqlTests
{
    private const string UnappliedAccessResult = "{\"externalMutationStarted\":false,\"retryEvidence\":{\"version\":1,\"transientFailure\":false,\"externalMutationStarted\":false,\"externalEffectPossible\":false,\"transactionRolledBack\":null}}";

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false, "none")]
    [InlineData(true, "none")]
    [InlineData(false, "observed")]
    [InlineData(true, "observed")]
    [InlineData(false, "unknown")]
    [InlineData(true, "unknown")]
    [InlineData(false, "late")]
    [InlineData(true, "late")]
    [InlineData(false, "platform")]
    [InlineData(true, "platform")]
    [InlineData(false, "detached")]
    [InlineData(true, "detached")]
    [InlineData(false, "logical-missing")]
    [InlineData(true, "logical-missing")]
    [InlineData(false, "logical-ambiguous")]
    [InlineData(true, "logical-ambiguous")]
    [InlineData(false, "physical-deviation")]
    [InlineData(true, "physical-deviation")]
    [InlineData(false, "certification-deviation")]
    [InlineData(true, "certification-deviation")]
    public async Task TechnicalDestinationCorrectionKeepsLogicalDependenciesAndProtectsPhysicalHistory(bool role, string evidence)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seeded = await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        var permission = await db.TechnicalPermissions.SingleAsync();
        var technicalRole = await db.TechnicalRoles.SingleAsync();
        var original = await db.TechnicalAccessResources.SingleAsync();
        if (role)
        {
            technicalRole.BusinessApplicationId = permission.BusinessApplicationId;
            technicalRole.ConnectorId = permission.ConnectorId;
            technicalRole.TechnicalAccessResourceId = original.Id;
            technicalRole.MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement;
            technicalRole.DefaultTargetScope = TechnicalRoleOperationTargetScopes.RoleOnly;
            technicalRole.Action = permission.Action;
            foreach (var type in new[] { "Query", "Grant", "Revoke", "Verify", "Rollback" })
                db.Add(new TechnicalRoleOperation { TechnicalRoleId = technicalRole.Id, OperationType = type,
                    ConfigurationSource = TechnicalRoleOperationConfigurationSources.Inherited });
        }
        var corrected = new TechnicalAccessResource { Code = "CORREGIDO", ResourceType = original.ResourceType,
            BusinessApplicationId = original.BusinessApplicationId, TechnicalConnectionId = original.TechnicalConnectionId,
            ExternalReference = "GRUPO_CORRECTO", ExternalReferenceType = original.ExternalReferenceType };
        var laborRole = new LaborRole { Code = "CORRECCION", Name = "Rol laboral" };
        var person = new Person { EmployeeNumber = "CORRECCION", FirstName = "Persona", LastName = "Prueba" };
        db.AddRange(corrected, laborRole, person); await db.SaveChangesAsync();
        if (evidence != "detached")
        {
            if (role) db.Add(new LaborRoleTechnicalRoleRequirement { LaborRoleId = laborRole.Id, TechnicalRoleId = technicalRole.Id });
            else db.Add(new LaborRoleTechnicalPermissionRequirement { LaborRoleId = laborRole.Id, TechnicalPermissionId = permission.Id });
            db.Add(new PersonAdditionalLaborRoleAssignment { PersonId = person.Id, LaborRoleId = laborRole.Id });
        }
        var account = new Account { PersonId = person.Id, TechnicalPlatformId = (await db.TechnicalPlatforms.SingleAsync()).Id, Username = "persona" };
        db.Add(account); await db.SaveChangesAsync();
        var task = new AccessRemediationTask { TaskNumber = "DESTINO-FALLIDO", AccountId = account.Id, PersonId = person.Id,
            TechnicalRoleId = role ? technicalRole.Id : null, TechnicalPermissionId = role ? null : permission.Id,
            Status = AccessRemediationStatuses.Failed, ResultSummary = evidence == "unknown" ? "{}" : UnappliedAccessResult };
        if (evidence != "detached") { db.Add(task); await db.SaveChangesAsync(); }
        if (evidence is "logical-missing" or "logical-ambiguous" or "physical-deviation" or "certification-deviation")
        {
            var campaign = new CertificationCampaign { Code = "DESTINO", Name = "Campaña histórica" };
            if (evidence == "certification-deviation") { db.Add(campaign); await db.SaveChangesAsync(); }
            db.Add(new AccessDeviation { AccountId = account.Id,
                TechnicalRoleId = role ? technicalRole.Id : null, TechnicalPermissionId = role ? null : permission.Id,
                DeviationType = evidence == "physical-deviation" ? AccessDeviationTypes.MissingRequiredAccess
                    : evidence == "logical-ambiguous" ? AccessDeviationTypes.AmbiguousRecipientAccount : AccessDeviationTypes.MissingRecipientAccount,
                Status = AccessDeviationStatuses.Closed, Description = "Historia conservada",
                CertificationCampaignId = evidence == "certification-deviation" ? campaign.Id : null });
            await db.SaveChangesAsync();
        }
        if (evidence is "platform" or "detached")
        {
            db.Add(new PlatformAccessChangeEvidence { AccountId = account.Id, Operation = "Grant", Status = "Failed",
                TechnicalRoleId = role ? technicalRole.Id : null, TechnicalPermissionId = role ? null : permission.Id });
            await db.SaveChangesAsync();
        }
        if (evidence == "observed") await ObserveAsync();
        var service = Service(db);
        async Task<Guid> ProposeAsync()
        {
            if (role)
            {
                var before = (await service.GetTechnicalRoleAsync(seeded.Role))!;
                var result = await service.SaveTechnicalRoleAsync(seeded.Role,
                    PutTechnicalRoleRequest.From(before).ToSaveRequest() with
                    { TechnicalAccessResourceId = corrected.PublicId, Resource = null });
                return result.ModelChangeTaskId!.Value;
            }
            var permissionBefore = (await service.GetTechnicalPermissionAsync(seeded.Permission))!;
            var permissionResult = await service.SaveTechnicalPermissionAsync(seeded.Permission,
                PutTechnicalPermissionRequest.From(permissionBefore).ToSaveRequest() with
                { TechnicalAccessResourceId = corrected.PublicId, Resource = null });
            return permissionResult.ModelChangeTaskId!.Value;
        }
        if (evidence is "observed" or "unknown" or "platform" or "detached" or "physical-deviation" or "certification-deviation")
            await Assert.ThrowsAsync<InvalidOperationException>(ProposeAsync);
        else
        {
            var proposalId = await ProposeAsync();
            var proposal = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == proposalId);
            proposal.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
            if (evidence == "late")
            {
                await ObserveAsync();
                await Assert.ThrowsAsync<InvalidOperationException>(() => service.ApplyProposedModelByInternalTaskIdAsync(proposal.Id));
            }
            else await service.ApplyProposedModelByInternalTaskIdAsync(proposal.Id);
        }
        await using var verify = fixture.CreateContext();
        var expectedResource = evidence is "none" or "logical-missing" or "logical-ambiguous" ? corrected.Id : original.Id;
        Assert.Equal(expectedResource, role
            ? (await verify.TechnicalRoles.SingleAsync()).TechnicalAccessResourceId
            : (await verify.TechnicalPermissions.SingleAsync()).TechnicalAccessResourceId);
        Assert.Equal("GRUPO_FICTICIO", (await verify.TechnicalAccessResources.SingleAsync(x => x.Id == original.Id)).ExternalReference);
        if (evidence != "detached")
            Assert.Equal(evidence == "unknown" ? "{}" : UnappliedAccessResult,
                (await verify.AccessRemediationTasks.SingleAsync(x => x.Id == task.Id)).ResultSummary);
        else Assert.Empty(await verify.AccessRemediationTasks.ToArrayAsync());
        Assert.Equal(evidence == "detached" ? 0 : 1, role ? await verify.LaborRoleTechnicalRoleRequirements.CountAsync()
            : await verify.LaborRoleTechnicalPermissionRequirements.CountAsync());
        if (evidence is "logical-missing" or "logical-ambiguous" or "physical-deviation" or "certification-deviation")
        {
            var history = await verify.AccessDeviations.SingleAsync();
            Assert.Equal(AccessDeviationStatuses.Closed, history.Status);
            Assert.Equal("Historia conservada", history.Description);
            Assert.Equal(role ? technicalRole.Id : (long?)null, history.TechnicalRoleId);
            Assert.Equal(role ? null : (long?)permission.Id, history.TechnicalPermissionId);
        }

        async Task ObserveAsync()
        {
            if (role) db.Add(new AccountTechnicalRoleAssignment { AccountId = account.Id, TechnicalRoleId = technicalRole.Id,
                ObservedState = TechnicalAccessAssignmentStates.Present, LastObservedAt = DateTimeOffset.UtcNow });
            else db.Add(new AccountTechnicalPermissionAssignment { AccountId = account.Id, TechnicalPermissionId = permission.Id,
                ObservedState = TechnicalAccessAssignmentStates.Present, LastObservedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        }
    }
}
