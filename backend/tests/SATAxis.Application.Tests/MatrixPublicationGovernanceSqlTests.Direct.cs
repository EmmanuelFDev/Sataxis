using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class MatrixPublicationGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task DirectModelChangeMatrixCreationAndDraftNeedSeparateVotesBeforePublication()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var seed = await SeedPublishedAsync(db);
        var actor = new Actor(seed.Requester);
        var audit = PartialUpdateSqlFixture.Audit(db);
        var boundary = new MatrixPublicBoundaryService(db);
        var tasks = new AccessChangeTaskApplicationService(db, actor, audit: audit);
        var matrices = new SecurityMatrixService(db, actor, audit, boundary, tasks);
        var decisions = new AccessChangeTaskApplicationService(db, new Actor(seed.Approver), audit: audit);
        db.Add(new ActionGovernancePolicy { Code = "CrearMatriz", Name = "Alta de Matriz", EntityType = nameof(SecurityMatrix),
            OperationType = ExecutionOperationTypes.Create, ExecutionMode = ActionExecutionModes.Governed,
            Status = GovernancePolicyStatuses.Active, RequiredApprovalCount = 1, ApprovalLevels = [new() { UserId = seed.Approver.PublicId }] });
        await db.SaveChangesAsync();
        var header = await boundary.ToMatrixResponseAsync(seed.Matrix);
        var create = new SATAxis.Application.Matrices.SaveSecurityMatrixRequest(header.MatrixGroupId, "RESERVA",
            "Propuesta", "", "ByUser", null, null, null, null, null, null, "") { OperationReason = "Proponer matriz" };
        var registration = await matrices.CreateLocalDefinitionAsync(create, Guid.NewGuid(), default);
        Assert.True(registration.Status == OperationStatus.Success, registration.Error);
        var reserved = registration.Value!;
        Assert.True(reserved.CreationPending);
        Assert.Equal("PendingApproval", reserved.GovernedTask!.ApplicationStatus);
        Assert.False(await db.SecurityMatrices.AnyAsync(x => x.PublicId == reserved.Id));
        Assert.NotNull(await matrices.ValidateMatrixMutationAsync(reserved.Id));
        var rejected = await db.ApprovalWorkflows.SingleAsync(x => x.SourceId == reserved.GovernedTask.Id);
        await using (var approvalRead = fixture.CreateContext())
        {
            Assert.True(await NotificationResourceState.ExistsAsync(approvalRead, rejected.ResourceType,
                rejected.ResourceInternalId, rejected.ResourceId, default));
            Assert.Null(await NotificationResourceState.FindPublicAsync(approvalRead, nameof(SecurityMatrix), reserved.Id, default));
        }
        await decisions.RejectAsync(reserved.GovernedTask.Id, new("Corregir nombre", rejected.PublicId));
        var resubmission = await matrices.CreateLocalDefinitionAsync(create with { Name = "Propuesta corregida" }, Guid.NewGuid(), default);
        Assert.Equal(reserved.Id, resubmission.Value!.Id);
        Assert.Equal("PendingApproval", resubmission.Value.GovernedTask!.ApplicationStatus);
        Assert.False(await db.SecurityMatrices.AnyAsync(x => x.PublicId == reserved.Id));

        async Task ApproveLocal(AccessChangeTaskDto task)
        {
            var approval = await db.ApprovalWorkflows.SingleAsync(x => x.SourceId == task.Id);
            var response = await decisions.ApproveAsync(task.Id, new("Revisado", approval.PublicId));
            Assert.Equal("Applied", Assert.IsType<AccessChangeTaskDto>(response.Value).ApplicationStatus);
        }
        await ApproveLocal(resubmission.Value.GovernedTask);
        Assert.Equal("Propuesta corregida", (await db.SecurityMatrices.SingleAsync(x => x.PublicId == reserved.Id)).Name);
        var draft = await matrices.CreateVersionAsync(seed.Matrix.PublicId, "Nueva cabecera");
        var before = await boundary.ToMatrixResponseAsync(seed.Matrix);
        var change = await matrices.SaveLocalDefinitionAsync(before.Id, WithName(before, "Cabecera del borrador"), Guid.NewGuid(), default);
        Assert.True(change.Status == OperationStatus.Success, change.Error);
        Assert.Equal("PendingApproval", change.Value!.GovernedTask!.ApplicationStatus);
        Assert.Equal("Vigente", (await boundary.ToMatrixResponseAsync(seed.Matrix)).Name);
        Assert.NotNull(await matrices.ValidateMatrixMutationAsync(before.Id));
        await ApproveLocal(change.Value.GovernedTask);
        await using var verify = fixture.CreateContext();
        var effective = await verify.SecurityMatrices.SingleAsync(x => x.Id == seed.Matrix.Id);
        Assert.Equal("Vigente", effective.Name);
        Assert.Equal(seed.Version.Id, effective.PublishedVersionId);
        Assert.True(effective.IsBaseline);
        var edited = await new MatrixPublicBoundaryService(verify).ToMatrixResponseAsync(effective);
        Assert.True(edited.EditingDraft);
        Assert.Equal(draft.Id, edited.CurrentVersionId);
        Assert.Equal("Cabecera del borrador", edited.Name);
        Assert.False(await verify.ExecutionQueueItems.AnyAsync(x => x.JobType != ExecutionQueueTypes.Notification));
        var submitted = await matrices.SubmitForApprovalAsync(seed.Matrix.PublicId, operationReason: "Solicitar publicación");
        Assert.Equal(UseCaseHttpStatus.Created, submitted.Status);
        var publication = await db.ExecutionQueueItems.SingleAsync(x => x.OperationType == ExecutionOperationTypes.PublishVersion);
        Assert.True(await db.ApprovalWorkflows.AnyAsync(x => x.SourceId == publication.PublicId && x.Status == "Pending"));
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task DirectModelChangeEffectiveMatrixHeaderAndDeletionKeepPublishedVersion()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var seed = await SeedPublishedAsync(db);
        var actor = new Actor(seed.Requester);
        var audit = PartialUpdateSqlFixture.Audit(db);
        var boundary = new MatrixPublicBoundaryService(db);
        var tasks = new AccessChangeTaskApplicationService(db, actor, audit: audit);
        var matrices = new SecurityMatrixService(db, actor, audit, boundary, tasks);
        var original = await boundary.ToMatrixResponseAsync(seed.Matrix);
        var changed = await matrices.SaveLocalDefinitionAsync(original.Id, WithName(original, "Cabecera aprobada"), Guid.NewGuid(), default);
        Assert.True(changed.Status == OperationStatus.Success, changed.Error);
        Assert.Equal("Vigente", changed.Value!.Name);
        var task = changed.Value.GovernedTask!;
        var approval = await db.ApprovalWorkflows.SingleAsync(x => x.SourceId == task.Id);
        var decisions = new AccessChangeTaskApplicationService(db, new Actor(seed.Approver), audit: audit);
        var response = await decisions.ApproveAsync(task.Id, new("Aprobar cabecera", approval.PublicId));
        Assert.Equal("Applied", Assert.IsType<AccessChangeTaskDto>(response.Value).ApplicationStatus);
        var blocked = await matrices.DeleteLocalSecurityMatrixAsync(original.Id, "Proteger la línea base", Guid.NewGuid(), default);
        Assert.True((int)blocked.Status >= 400);
        Assert.Single(await db.ModelChangeRequests.ToListAsync());

        var other = new SecurityMatrix { MatrixGroupId = seed.Matrix.MatrixGroupId, Code = "RETIRAR", Name = "Borrador",
            MatrixType = "ByUser", Status = SecurityMatrixStatuses.Draft };
        db.Add(other);
        await db.SaveChangesAsync();
        var removed = await matrices.DeleteLocalSecurityMatrixAsync(other.PublicId, "Descartar borrador", Guid.NewGuid(), default);
        Assert.Equal("Applied", Assert.IsType<AccessChangeTaskDto>(removed.Value).ApplicationStatus);
        await using var verify = fixture.CreateContext();
        Assert.True(await verify.SecurityMatrices.IgnoreQueryFilters().AnyAsync(x => x.Id == other.Id && x.IsDeleted));
        var effective = await verify.SecurityMatrices.SingleAsync(x => x.Id == seed.Matrix.Id);
        Assert.Equal("Cabecera aprobada", effective.Name);
        Assert.Equal(seed.Version.Id, effective.PublishedVersionId);
        Assert.True(await verify.SecurityMatrixVersions.AnyAsync(x => x.Id == seed.Version.Id && x.Status == SecurityMatrixVersionStatuses.Published));
        Assert.Single(await verify.SecurityMatrixRows.ToListAsync());
        Assert.False(await verify.ExecutionQueueItems.AnyAsync(x => x.JobType != ExecutionQueueTypes.Notification));
    }
}
