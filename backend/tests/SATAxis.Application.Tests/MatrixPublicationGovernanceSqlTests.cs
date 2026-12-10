using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class MatrixPublicationGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PublicationRequiresConfiguredApproversAndPreservesTheDraftUntilTheFrozenVersionIsApproved()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var role = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Administrador", IsActive = true };
        var requester = new SysUser { Username = "solicitante", DisplayName = "Solicitante", Email = "solicitante@example.invalid", IsActive = true };
        var approver = new SysUser { Username = "aprobador", DisplayName = "Aprobador", Email = "aprobador@example.invalid", IsActive = true };
        var group = new MatrixGroup { Code = "GRUPO", Name = "Grupo de prueba" };
        db.AddRange(role, requester, approver, group, new SystemParameter { Key = "SystemTimeZoneId", Value = "UTC" });
        await db.SaveChangesAsync();
        db.AddRange(new SysUserRole { SysUserId = requester.Id, SysRoleId = role.Id },
            new SysUserRole { SysUserId = approver.Id, SysRoleId = role.Id });
        var matrix = new SecurityMatrix { MatrixGroupId = group.Id, Code = "PUBLICACION", Name = "Matriz de prueba",
            MatrixType = "ByUser", Status = SecurityMatrixStatuses.Loaded };
        db.Add(matrix);
        await db.SaveChangesAsync();
        var matrixId = matrix.PublicId;
        db.ChangeTracker.Clear();
        matrix = await db.SecurityMatrices.SingleAsync(x => x.PublicId == matrixId);
        Assert.True(matrix.Id > 0);
        var version = new SecurityMatrixVersion { SecurityMatrixId = matrix.Id, VersionNumber = 1,
            Status = SecurityMatrixVersionStatuses.Loaded, ChangeSummary = "Borrador conservado" };
        db.Add(version);
        await db.SaveChangesAsync();
        var versionId = version.PublicId;
        db.ChangeTracker.Clear();
        version = await db.SecurityMatrixVersions.SingleAsync(x => x.PublicId == versionId);
        matrix = await db.SecurityMatrices.SingleAsync(x => x.PublicId == matrixId);
        Assert.True(version.Id > 0);
        matrix.CurrentVersionId = version.Id;
        db.Add(new SecurityMatrixRow { SecurityMatrixVersionId = version.Id, RowNumber = 1,
            ExpectedAccessType = "Allowed", MatrixPattern = "ByUser", DynamicValuesJson = "{}", Status = "Active" });
        await db.SaveChangesAsync();
        var originalVersion = version.RowVersion.ToArray();
        var originalMatrixVersion = matrix.RowVersion.ToArray();
        var matrixService = Service(db, requester);

        var missing = await Assert.ThrowsAsync<InvalidOperationException>(() => matrixService.SubmitForApprovalAsync(matrix.PublicId, operationReason: "Publicar matriz"));
        Assert.Contains("Debe configurar los niveles y sus aprobadores", missing.Message);
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
        Assert.Empty(await db.ApprovalWorkflows.ToArrayAsync());
        Assert.Empty(await db.AccessChangeEntitySnapshots.ToArrayAsync());
        matrix = await db.SecurityMatrices.SingleAsync();
        version = await db.SecurityMatrixVersions.SingleAsync();
        Assert.Equal(originalMatrixVersion, matrix.RowVersion);
        Assert.Equal(originalVersion, version.RowVersion);
        Assert.Equal(SecurityMatrixVersionStatuses.Loaded, version.Status);
        Assert.Null(version.SubmittedAt);
        Assert.False(matrix.IsBaseline);

        db.Add(new ActionGovernancePolicy { Code = "PUBLICAR", Name = "Publicación de Matriz",
            EntityType = nameof(SecurityMatrix), OperationType = ExecutionOperationTypes.PublishVersion,
            ExecutionMode = ActionExecutionModes.Governed, Status = GovernancePolicyStatuses.Active,
            RequiredApprovalCount = 1, ApprovalLevels = [new() { UserId = approver.PublicId }] });
        await db.SaveChangesAsync();
        var submitted = await matrixService.SubmitForApprovalAsync(matrix.PublicId, operationReason: "Publicar matriz");
        Assert.Equal(UseCaseHttpStatus.Created, submitted.Status);
        var task = await db.ExecutionQueueItems.SingleAsync();
        var workflow = await db.ApprovalWorkflows.SingleAsync();
        Assert.Equal(approver.PublicId, Assert.Single(workflow.Levels).UserId);
        Assert.Equal("Pending", workflow.Status);
        Assert.Equal(SecurityMatrixVersionStatuses.PendingApproval, version.Status);
        Assert.False(matrix.IsBaseline);
        Assert.Null(matrix.PublishedVersionId);
        Assert.Equal(UseCaseHttpStatus.Conflict,
            (await matrixService.ApplyPublishVersionByInternalIdAsync(matrix.Id, task.Id)).Status);

        var approved = await new AccessChangeTaskApplicationService(db, new Actor(approver))
            .ApproveAsync(task.PublicId, new("Versión revisada", workflow.PublicId));
        Assert.Equal(UseCaseHttpStatus.Ok, approved.Status);
        Assert.Equal(SecurityMatrixVersionStatuses.Approved, version.Status);
        Assert.False(matrix.IsBaseline);
        task.Status = ExecutionQueueStatuses.Running;
        task.StartedAt = DateTimeOffset.UtcNow; task.Attempts = 1;
        await db.SaveChangesAsync();
        Assert.Single(await db.NotificationOccurrences.Where(x => x.ExecutionId == task.PublicId && x.EventKey.StartsWith("independent-process:")).ToArrayAsync());
        Assert.Equal(UseCaseHttpStatus.Ok,
            (await matrixService.ApplyPublishVersionByInternalIdAsync(matrix.Id, task.Id)).Status);
        Assert.True(matrix.IsBaseline);
        Assert.Equal(version.Id, matrix.PublishedVersionId);
        Assert.Equal(SecurityMatrixVersionStatuses.Published, version.Status);
        var publishedAt = version.PublishedAt;
        Assert.Equal(UseCaseHttpStatus.Ok,
            (await matrixService.ApplyPublishVersionByInternalIdAsync(matrix.Id, task.Id)).Status);
        Assert.Equal(publishedAt, version.PublishedAt);
        task.Status = ExecutionQueueStatuses.Completed; task.FinishedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync();
        task.UpdatedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync();
        var publicationFacts = await db.NotificationOccurrences.Where(x => x.ExecutionId == task.PublicId && x.EventKey.StartsWith("independent-process:")).ToArrayAsync();
        Assert.Equal(2, publicationFacts.Length); Assert.Single(publicationFacts, x => x.Kind == "ProcessResult" && x.Severity == "Success");
        await using var verify = fixture.CreateContext();
        var persistedMatrix = await verify.SecurityMatrices.SingleAsync(x => x.PublicId == matrixId);
        var persistedVersion = await verify.SecurityMatrixVersions.SingleAsync(x => x.PublicId == versionId);
        Assert.True(persistedMatrix.IsBaseline);
        Assert.Equal(persistedVersion.Id, persistedMatrix.PublishedVersionId);
        Assert.Equal(SecurityMatrixVersionStatuses.Published, persistedVersion.Status);
        Assert.Equal(publishedAt, persistedVersion.PublishedAt);
        Assert.Equal("Approved", (await verify.ApprovalWorkflows.SingleAsync()).Status);
        Assert.Single(await verify.SecurityMatrixRows.ToArrayAsync());
    }

    private static SecurityMatrixService Service(SataxisDbContext db, SysUser user, IAuditWriter? audit = null) =>
        new(db, new Actor(user), audit ?? PartialUpdateSqlFixture.Audit(db), new MatrixPublicBoundaryService(db),
            new AccessChangeTaskApplicationService(db, new Actor(user)));

    private sealed class Actor(SysUser user) : ICurrentSysUserService
    {
        public long? SysUserId => user.Id;
        public Guid? SysUserPublicId => user.PublicId;
        public string Username => user.Username;
        public IReadOnlyList<string> Roles => [SysRoleCodes.SuperAdministrator];
        public string IpAddress => "127.0.0.1";
        public string UserAgent => "Prueba de publicación de matriz";
        public string CorrelationId => "publicacion-matriz";
        public string RequestPath => "/api/securitymatrices";
        public string HttpMethod => "POST";
    }
}
