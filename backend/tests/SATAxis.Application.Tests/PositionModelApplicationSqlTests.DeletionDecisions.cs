using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class PositionModelApplicationSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(nameof(Person), false), InlineData(nameof(Person), true)]
    [InlineData(nameof(Position), false), InlineData(nameof(Position), true)]
    [InlineData(nameof(LaborRole), false), InlineData(nameof(LaborRole), true)]
    [InlineData(nameof(OrganizationUnit), false), InlineData(nameof(OrganizationUnit), true)]
    public async Task FormalDeletionNotifiesItsOwnApproverAndCannotApplyAnUndecidedOrRejectedProposal(string entityType, bool approve)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await using var db = fixture.CreateContext();
        var (requester, approver) = await ActorsAsync(db);
        var entity = await DecisionDeletionTargetAsync(db, entityType);
        db.Add(Policy(entityType, ExecutionOperationTypes.Delete, approver)); await db.SaveChangesAsync();
        var originalVersion = entity.RowVersion.ToArray(); var service = Deletions(db, new Actor(requester));
        Assert.Equal(UseCaseHttpStatus.Created, (await RequestDecisionDeletionAsync(service, entity)).Status);
        var task = await db.ExecutionQueueItems.SingleAsync(); Assert.Equal(ExecutionOperationTypes.Delete, task.OperationType);
        Assert.Equal(entityType, task.EntityType); Assert.Equal(ExecutionQueueStatuses.Paused, task.Status);
        var flow = await db.ApprovalWorkflows.SingleAsync(x => x.SourceId == task.PublicId && x.IsCurrent);
        await CatalogCommandApprovalSqlAssertions.VerifyNoticeAsync(db, approver.Id, task.PublicId, flow.PublicId);
        await RunAsync(db, task);
        await Assert.ThrowsAsync<InvalidOperationException>(() => ApplyDecisionDeletionAsync(service, entity, task.Id));
        db.ChangeTracker.Clear(); task = await db.ExecutionQueueItems.SingleAsync();
        var pending = await ReadDecisionDeletionTargetAsync(db, entity); Assert.False(pending.IsDeleted); Assert.Equal(originalVersion, pending.RowVersion);
        task.Status = ExecutionQueueStatuses.Paused; await db.SaveChangesAsync();
        var decisions = new AccessChangeTaskApplicationService(db, new Actor(approver));
        Assert.Equal(UseCaseHttpStatus.Ok, (approve ? await decisions.ApproveAsync(task.PublicId)
            : await decisions.RejectAsync(task.PublicId, new("Conservar el registro"))).Status);
        await RunAsync(db, task);
        if (approve) Assert.Equal(UseCaseHttpStatus.Ok, (await ApplyDecisionDeletionAsync(service, entity, task.Id)).Status);
        else await Assert.ThrowsAsync<InvalidOperationException>(() => ApplyDecisionDeletionAsync(service, entity, task.Id));
        await using var verify = fixture.CreateContext();
        var effective = await ReadDecisionDeletionTargetAsync(verify, entity); Assert.Equal(approve, effective.IsDeleted);
        var snapshot = await verify.AccessChangeEntitySnapshots.SingleAsync(); Assert.Equal(approve, snapshot.AppliedAt.HasValue);
        Assert.Equal(approve ? 1 : 0, await verify.AuditLogs.CountAsync(x => x.Action == "Delete" && x.TargetEntityType == entityType));
        if (effective is Person person) { Assert.Equal("Active", person.EmploymentStatus); Assert.Equal("Conservar", person.Notes); }
        if (approve)
        {
            Assert.Equal(UseCaseHttpStatus.Ok, (await ApplyDecisionDeletionAsync(service, entity, task.Id)).Status);
            Assert.Equal(effective.RowVersion, (await ReadDecisionDeletionTargetAsync(verify, entity)).RowVersion);
            Assert.Equal(1, await verify.AuditLogs.CountAsync(x => x.Action == "Delete" && x.TargetEntityType == entityType));
        }
    }

    private static async Task<PublicEntity> DecisionDeletionTargetAsync(SataxisDbContext db, string entityType)
    {
        var type = new OrganizationUnitType { Code = "DECISION", Name = "Tipo de prueba" };
        db.AddRange(type, new SystemParameter { Key = "SystemTimeZoneId", Value = "UTC" }); await db.SaveChangesAsync();
        PublicEntity entity = entityType switch
        {
            nameof(Person) => new Person { EmployeeNumber = "DECISION", FirstName = "Persona", LastName = "Prueba", EmploymentStatus = "Active", Notes = "Conservar" },
            nameof(Position) => new Position { Code = "DECISION", Name = "Posición de prueba" },
            nameof(LaborRole) => new LaborRole { Code = "DECISION", Name = "Rol Laboral de prueba" },
            nameof(OrganizationUnit) => new OrganizationUnit { Code = "DECISION", Name = "Unidad de prueba", OrganizationUnitTypeId = type.Id },
            _ => throw new ArgumentOutOfRangeException(nameof(entityType))
        };
        db.Add(entity); await db.SaveChangesAsync(); return entity;
    }

    private static Task<UseCaseResponse> RequestDecisionDeletionAsync(FormalOrganizationLifecycleService service, PublicEntity entity)
        => entity is Person ? service.DeletePersonAsync(entity.PublicId, operationReason: "Eliminar la Persona del caso de decisión SQL")
            : RequestDeletionAsync(service, entity);

    private static Task<UseCaseResponse> ApplyDecisionDeletionAsync(FormalOrganizationLifecycleService service, PublicEntity entity, long taskId)
        => entity is Person ? service.ApplyDeletePersonByInternalIdAsync(entity.Id, taskId) : ApplyDeletionAsync(service, entity, taskId);

    private static async Task<PublicEntity> ReadDecisionDeletionTargetAsync(SataxisDbContext db, PublicEntity entity) => entity switch
    {
        Person => await db.Persons.AsNoTracking().IgnoreQueryFilters().SingleAsync(x => x.Id == entity.Id),
        Position => await db.Positions.AsNoTracking().IgnoreQueryFilters().SingleAsync(x => x.Id == entity.Id),
        LaborRole => await db.LaborRoles.AsNoTracking().IgnoreQueryFilters().SingleAsync(x => x.Id == entity.Id),
        OrganizationUnit => await db.OrganizationUnits.AsNoTracking().IgnoreQueryFilters().SingleAsync(x => x.Id == entity.Id),
        _ => throw new ArgumentOutOfRangeException(nameof(entity))
    };
}
