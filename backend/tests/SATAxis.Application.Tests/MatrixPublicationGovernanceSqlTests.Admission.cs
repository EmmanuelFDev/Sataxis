using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Matrices;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class MatrixPublicationGovernanceSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false, false)] [InlineData(true, false)] [InlineData(false, true)] [InlineData(true, true)]
    public async Task MatrixAndItsGroupCannotFreezeIncompatibleDefinitions(bool groupFirst, bool legacy)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedPublishedAsync(db);
        var group = await db.MatrixGroups.SingleAsync();
        db.ActionGovernancePolicies.Add(new() { Code = "GRUPO-ADMISION", Name = "Modificar Grupo",
            EntityType = nameof(MatrixGroup), OperationType = ExecutionOperationTypes.UpdateAttributes,
            ExecutionMode = ActionExecutionModes.Governed, Status = "Active", RequiredApprovalCount = 1,
            ApprovalLevels = [new() { UserId = seed.Approver.PublicId }] }); await db.SaveChangesAsync();
        var groups = new MatrixGroupManagementService(db,
            new AccessChangeTaskApplicationService(db, new Actor(seed.Requester)), PartialUpdateSqlFixture.Audit(db));
        var matrices = Service(db, seed.Requester);
        var original = await new MatrixPublicBoundaryService(db).ToMatrixResponseAsync(seed.Matrix);
        Task<OperationResult<MatrixGroupResponse>> Group() => groups.UpdateAsync(group.PublicId, new()
            { RowVersion = group.RowVersion, Name = "Grupo propuesto", Description = group.Description, OperationReason = "Modificar Grupo." });
        Task<OperationResult<SecurityMatrixResponse>> Matrix() => matrices.UpdateDefinitionAsync(original.Id, WithName(original, "Matriz propuesta"));
        Assert.Equal(OperationStatus.Success, groupFirst ? (await Group()).Status : (await Matrix()).Status);
        var task = await db.ExecutionQueueItems.SingleAsync(); var notices = await db.NotificationOccurrences.CountAsync();
        if (legacy) { ModelAdmissionSqlTestEvidence.RemoveAdmission(task); await db.SaveChangesAsync(); }
        Assert.Equal(OperationStatus.Conflict, groupFirst ? (await Matrix()).Status : (await Group()).Status);
        Assert.Equal(task.PublicId, (await db.ExecutionQueueItems.AsNoTracking().SingleAsync()).PublicId);
        Assert.Equal(notices, await db.NotificationOccurrences.CountAsync());
        Assert.Equal(original.RowVersion, (await db.SecurityMatrices.AsNoTracking().SingleAsync()).RowVersion);
        Assert.Equal(group.RowVersion, (await db.MatrixGroups.AsNoTracking().SingleAsync()).RowVersion);
    }
}
