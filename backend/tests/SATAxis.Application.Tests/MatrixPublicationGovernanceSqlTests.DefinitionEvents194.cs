using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class MatrixPublicationGovernanceSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false), InlineData(true)]
    public async Task InternalMatrixDefinitionEvents194KeepOneResultForUpdateAndDeleteWithoutPublishingRoutes(bool governed)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext(); var seed = await SeedPublishedAsync(setup);
        var owner = new Person { EmployeeNumber = "MATRIZ194", FirstName = "Responsable", LastName = "Matriz" };
        setup.Add(owner); await setup.SaveChangesAsync(); seed.Approver.PersonId = owner.Id;
        foreach (var policy in await setup.ActionGovernancePolicies.ToArrayAsync())
        {
            policy.ExecutionMode = governed ? ActionExecutionModes.Governed : ActionExecutionModes.Immediate;
            policy.RequiredApprovalCount = governed ? 1 : 0;
            policy.ApprovalLevels = governed ? [new() { UserId = seed.Approver.PublicId }] : [];
        }
        setup.Add(new ActionGovernancePolicy { Code = "BAJA194", Name = "Baja de Matriz", EntityType = nameof(SecurityMatrix),
            OperationType = ExecutionOperationTypes.Delete, ExecutionMode = governed ? ActionExecutionModes.Governed : ActionExecutionModes.Immediate,
            Status = GovernancePolicyStatuses.Active, RequiredApprovalCount = governed ? 1 : 0,
            ApprovalLevels = governed ? [new() { UserId = seed.Approver.PublicId }] : [] });
        var matrix = new SecurityMatrix { MatrixGroupId = seed.Matrix.MatrixGroupId, Code = "LOCAL194", Name = "Matriz local",
            MatrixType = "ByUser", Status = SecurityMatrixStatuses.Draft, OwnerPersonId = owner.Id };
        setup.Add(matrix); await setup.SaveChangesAsync();
        var actor = new Actor(seed.Requester);
        await using var db = new SataxisDbContext(fixture.Options, actor);
        var boundary = new MatrixPublicBoundaryService(db);
        var audit = PartialUpdateSqlFixture.Audit(db);
        var service = new SecurityMatrixService(db, actor, audit, boundary, new AccessChangeTaskApplicationService(db, actor, audit: audit));
        var changed = await service.UpdateDefinitionAsync(matrix.PublicId, WithName(await boundary.ToMatrixResponseAsync(await db.SecurityMatrices.SingleAsync(x => x.Id == matrix.Id)), "Nombre actualizado"));
        Assert.True(changed.Status == OperationStatus.Success, changed.Error);
        async Task Finish(string operation)
        {
            var root = await db.ExecutionQueueItems.SingleOrDefaultAsync(x => x.EntityType == nameof(SecurityMatrix) && x.EntityId == matrix.Id
                && x.OperationType == operation && x.FinishedAt == null);
            if (root is null) { Assert.True(operation == ExecutionOperationTypes.UpdateAttributes || !governed); return; }
            Assert.True(governed); await ApproveAsync(db, seed.Approver, root);
            root.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
            if (operation == ExecutionOperationTypes.Delete) await service.ApplyDeleteMatrixByInternalIdAsync(matrix.Id, root.Id);
            else await service.ApplyDefinitionByInternalTaskIdAsync(root.Id);
            await new ExecutionQueueService(db).CompleteByInternalIdAsync(root.Id, new(true));
        }
        await Finish(ExecutionOperationTypes.UpdateAttributes);
        var applied = await boundary.ToMatrixResponseAsync(await db.SecurityMatrices.SingleAsync(x => x.Id == matrix.Id));
        Assert.Null((await service.UpdateDefinitionAsync(matrix.PublicId, SATAxis.Application.Matrices.PutSecurityMatrixRequest.From(applied))).Value!.GovernedTask);
        var deleted = governed
            ? await service.DeleteMatrixAsync(matrix.PublicId, operationReason: "Baja local de prueba")
            : await service.DeleteLocalSecurityMatrixAsync(matrix.PublicId, "Baja local de prueba", Guid.NewGuid(), default);
        if (!governed) Assert.Equal("Applied", Assert.IsType<AccessChangeTaskDto>(deleted.Value).ApplicationStatus);
        Assert.True((int)deleted.Status < 400); await Finish(ExecutionOperationTypes.Delete);
        var facts = await db.NotificationOccurrences.Where(x => x.SourceType == "Catalog" && x.ResourceId == matrix.PublicId).ToArrayAsync();
        Assert.Equal(2, facts.Length);
        foreach (var fact in facts)
        {
            Assert.Equal("ProcessResult", fact.Kind);
            Assert.Equal(new[] { seed.Requester.Id, seed.Approver.Id }.Order(), await db.UserNotifications.Where(x => x.NotificationOccurrenceId == fact.Id)
                .Select(x => x.RecipientSysUserId).OrderBy(x => x).ToArrayAsync());
        }
        Assert.True(await db.SecurityMatrices.IgnoreQueryFilters().AnyAsync(x => x.Id == matrix.Id && x.IsDeleted));
        Assert.True(await db.SecurityMatrixVersions.AnyAsync(x => x.Id == seed.Version.Id && x.Status == SecurityMatrixVersionStatuses.Published));
        Assert.Empty(await db.NotificationOccurrences.Where(x => x.Kind == "ProcessStarted" || x.SourceType == "Model" && x.Kind == "ProcessResult").ToArrayAsync());
    }
}
