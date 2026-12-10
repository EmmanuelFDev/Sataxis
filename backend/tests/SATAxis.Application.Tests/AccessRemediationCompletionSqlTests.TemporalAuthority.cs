using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed partial class AccessRemediationCompletionSqlTests
{
    [Theory]
    [InlineData("AgileTribe", false, false)] [InlineData("AgileSquad", true, false)]
    [InlineData("AgileRole", false, false)] [InlineData("AgileStructureRoleConfiguration", true, false)]
    [InlineData("PersonAgileRoleAssignment", false, false)] [InlineData("FormalExpiration", true, false)]
    [InlineData("AdditionalRole", false, false)] [InlineData("Exception", true, false)]
    [InlineData("OrganizationalStart", false, true)] [InlineData("AdditionalRoleStart", true, true)]
    [InlineData("AgileAssignmentStart", false, true)] [InlineData("AgileRole", true, true)]
    public async Task ScheduledModelAuthorityDoesNotWaiveIndependentAccessApproval(string source, bool role, bool grant)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture, role, reserveQueue: false);
        await using var db = fixture.CreateContext();
        var (personId, root) = await TemporalRootAsync(db, seed, source, grant);
        var expected = await SeedTemporalAccessPolicyAsync(db, seed);
        var operation = grant ? "Grant" : "Revoke";
        var actual = await ResolveTemporalAccessPolicyAsync(db, seed, personId, root.Id, operation);
        Assert.Equal(1, actual.RequiredApprovalCount);
        Assert.Equal(expected.PolicyIds, actual.PolicyIds);
        Assert.Equal(expected.ApprovalLevels![0].UserId, actual.ApprovalLevels![0].UserId);
        Assert.Equal(expected.RequiresJustification, actual.RequiresJustification);
        Assert.Equal(expected.RequiresEvidence, actual.RequiresEvidence);
        var checkpoint = PolicyAccessReconciliationCheckpoint.Read(root.ResultJson)!;
        Assert.True(checkpoint.PersonScopes[personId].AllowsPhysicalOperation(seed.AccountId,
            role ? seed.AccessId : null, role ? null : seed.AccessId, operation));
        using var proof = JsonDocument.Parse(root.ResultJson);
        var destinations = proof.RootElement.GetProperty(TemporalAccessDestinationBinding.ResultProperty)
            .Deserialize<TemporalAccessDestinationBinding[]>();
        var destination = Assert.Single(destinations!);
        Assert.Equal(role ? seed.AccessId : (long?)null, destination.RoleId);
        Assert.Equal(role ? null : (long?)seed.AccessId, destination.PermissionId);
        var connection = await db.TechnicalConnections.SingleAsync();
        connection.ConfigurationJson = "{\"server\":\"servidor-corregido\",\"port\":1444}";
        await db.SaveChangesAsync();
        var retry = await ResolveTemporalAccessPolicyAsync(db, seed, personId, root.Id, operation);
        Assert.Equal(actual.PolicyIds, retry.PolicyIds);
        Assert.Equal(actual.RequiredApprovalCount, retry.RequiredApprovalCount);
    }

    private static async Task<EffectiveAccessGovernancePolicyDto> SeedTemporalAccessPolicyAsync(SataxisDbContext db, Seed seed)
    {
        if (await db.AccessGovernancePolicies.AnyAsync(x => x.Code == "APROBACION-ACCESO"))
            return await ResolveTemporalAccessPolicyAsync(db, seed, 0, null);
        db.Add(new AccessGovernancePolicy
        {
            Code = "APROBACION-ACCESO", Name = "Aprobación independiente del acceso",
            TechnicalRoleId = seed.Role ? seed.AccessId : null,
            TechnicalPermissionId = seed.Role ? null : seed.AccessId,
            RequiredApprovalCount = 1, Status = "Active", RequiresEvidence = true,
            ApprovalLevels = await SeedApprovalLevelsAsync(db, 1)
        });
        await db.SaveChangesAsync();
        return await ResolveTemporalAccessPolicyAsync(db, seed, 0, null);
    }

    private static Task<EffectiveAccessGovernancePolicyDto> ResolveTemporalAccessPolicyAsync(SataxisDbContext db, Seed seed,
        long personId, long? origin, string operation = "Revoke") =>
        new AccessGovernancePolicyService(db).ResolveForHistoricalOriginAsync([], seed.Role ? seed.AccessId : null,
            seed.Role ? null : seed.AccessId, operation, personId, origin, default);
    private static async Task<(long PersonId, ExecutionQueueItem Root)> TemporalRootAsync(
        SataxisDbContext db, Seed seed, string sourceType, bool grant = false, bool unboundedAccounts = false)
    {
        var due = DateTimeOffset.UtcNow.AddMinutes(-1);
        var person = new Person { FirstName = "Persona", LastName = "Vigencia" };
        db.Add(person); await db.SaveChangesAsync();
        (await db.Accounts.SingleAsync(x => x.Id == seed.AccountId)).PersonId = person.Id;
        (await db.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId)).PersonId = person.Id;
        PublicEntity source;
        switch (sourceType)
        {
            case "AgileTribe": source = new AgileTribe { Code = "TR", Name = "Tribu", StartDate = grant ? due : null, EndDate = grant ? null : due }; break;
            case "AgileSquad":
                var tribe = new AgileTribe { Code = "TR", Name = "Tribu" }; db.Add(tribe); await db.SaveChangesAsync();
                source = new AgileSquad { Code = "SQ", Name = "Squad", TribeId = tribe.Id, StartDate = grant ? due : null, EndDate = grant ? null : due }; break;
            case "AgileRole": source = new AgileRole { Code = "AR", Name = "Rol", ValidFrom = grant ? due : null, ValidTo = grant ? null : due }; break;
            case "AgileStructureRoleConfiguration":
            case "PersonAgileRoleAssignment":
            case "AgileAssignmentStart":
                var role = new AgileRole { Code = "AR", Name = "Rol" }; var chapter = new AgileChapter { Code = "CH", Name = "Chapter" };
                db.AddRange(role, chapter); await db.SaveChangesAsync();
                source = sourceType == "AgileStructureRoleConfiguration"
                    ? new AgileStructureRoleConfiguration { AgileRoleId = role.Id, ChapterId = chapter.Id, StructureType = "Chapter", ValidFrom = grant ? due : null, ValidTo = grant ? null : due }
                    : new PersonAgileRoleAssignment { PersonId = person.Id, AgileRoleId = role.Id, ChapterId = chapter.Id, StructureType = "Chapter", StartDate = grant ? due : null, EndDate = grant ? null : due, Status = "Activo" };
                break;
            case "FormalExpiration":
            case "OrganizationalStart":
                var type = new OrganizationUnitType { Code = "UT", Name = "Tipo" }; var position = new Position { Code = "POS", Name = "Posición" };
                db.AddRange(type, position); await db.SaveChangesAsync();
                var unit = new OrganizationUnit { Code = "UNIT", Name = "Unidad", OrganizationUnitTypeId = type.Id }; db.Add(unit); await db.SaveChangesAsync();
                var unitPosition = new OrganizationUnitPosition { OrganizationUnitId = unit.Id, PositionId = position.Id }; db.Add(unitPosition); await db.SaveChangesAsync();
                source = new PersonOrganizationalAssignment { PersonId = person.Id, OrganizationUnitPositionId = unitPosition.Id,
                    ValidFrom = grant ? due : due.AddDays(-1), ValidTo = grant ? null : due }; break;
            case "AdditionalRole":
            case "AdditionalRoleStart":
                var labor = new LaborRole { Code = "LAB", Name = "Rol Laboral" }; db.Add(labor); await db.SaveChangesAsync();
                source = new PersonAdditionalLaborRoleAssignment { PersonId = person.Id, LaborRoleId = labor.Id, ValidFrom = grant ? due : null, ValidTo = grant ? null : due }; break;
            case "Exception":
                var user = new SysUser { Username = "aprobador", Email = "aprobador@example.invalid" }; db.Add(user); await db.SaveChangesAsync();
                source = new AccessPolicyException { ExpiresAt = due, ApprovedBySysUserId = user.Id, Status = "Active" }; break;
            default: throw new InvalidOperationException("Fuente de prueba desconocida.");
        }
        db.Add(source); await db.SaveChangesAsync();
        source.CreatedAt = due.AddDays(-1);
        await db.SaveChangesAsync();
        var root = new ExecutionQueueItem { QueueName = ExecutionQueueNames.IamAccess, JobType = ExecutionQueueTypes.AccessModelReconciliation,
            EntityType = source.GetType().Name, EntityId = source.Id, RequestSource = "SATAxis.AgileExpiration", OperationType = "Expire",
            AvailableAt = due, CreatedAt = due.AddDays(-1), Status = ExecutionQueueStatuses.Running,
            PayloadJson = JsonSerializer.Serialize(new { sourceType, expirationAt = due, activationAt = due }) };
        if (grant)
        {
            root.RequestSource = sourceType.EndsWith("Start", StringComparison.Ordinal) ? "SATAxis.PersonDefinition" : "SATAxis.AgileValidityAuthorization";
            if (!sourceType.EndsWith("Start", StringComparison.Ordinal)) root.Status = ExecutionQueueStatuses.Completed;
            root.OperationType = sourceType.EndsWith("Start", StringComparison.Ordinal) ? "AssignRelation" : "Activate";
        }
        if (sourceType == "FormalExpiration")
        {
            root.RequestSource = "SATAxis.FormalOrganizationExpiration"; root.OperationType = "RemoveRelation";
        }
        if (sourceType == "AdditionalRole")
        {
            root.RequestSource = AdditionalLaborRoleRemovalRegistration.ExpirationSource;
            root.JobType = ExecutionQueueTypes.LaborRoleRemoval; root.OperationType = "RemoveRelation";
        }
        if (sourceType == "Exception")
        {
            root.RequestSource = "SATAxis.AccessPolicyException"; root.EntityType = "AccessPolicyExceptionExpiration:" + source.Id;
            root.OperationType = "Reconcile"; root.AvailableAt = due.AddTicks(1);
        }
        root.ResultJson = new PolicyAccessReconciliationCheckpoint(root.EntityType, source.Id,
            new Dictionary<long, PolicyAccessReconciliationScope> { [person.Id] = new([], seed.Role ? [seed.AccessId] : [], seed.Role ? [] : [seed.AccessId],
                AccountIds: unboundedAccounts ? null : [seed.AccountId], ReconcileRemovedTargets: !grant, GrantTechnicalRoleIds: grant && seed.Role ? [seed.AccessId] : [],
                GrantTechnicalPermissionIds: grant && !seed.Role ? [seed.AccessId] : []) }).Write("{}");
        db.Add(root); await db.SaveChangesAsync();
        await TemporalAccessDestinationBinding.CaptureAsync(db, root, default);
        // El DbContext asigna CreatedAt al insertar. Simular la programación persistida
        // de ayer mediante SQL, sin sustituir el reloj del comprobador de producción.
        await db.ExecutionQueueItems.Where(x => x.Id == root.Id).ExecuteUpdateAsync(update =>
            update.SetProperty(x => x.CreatedAt, due.AddDays(-1)));
        await db.Entry(root).ReloadAsync();
        if (sourceType == "AdditionalRole")
        {
            db.Add(new AccessChangeEntitySnapshot { ExecutionQueueItemId = root.Id, EntityType = root.EntityType, EntityId = source.Id,
                BeforeJson = JsonSerializer.Serialize(new { PersonId = person.Id, ValidTo = due }) }); await db.SaveChangesAsync();
        }
        return (person.Id, root);
    }
}
