using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Matrices;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed class MatrixGroupLifecycleTests
{
    [Fact]
    public void GroupUsesRequiredNoActionForeignKeysAndAGlobalUniqueCode()
    {
        using var db = CreateDbContext();
        var group = db.Model.FindEntityType(typeof(MatrixGroup))!;
        var matrix = db.Model.FindEntityType(typeof(SecurityMatrix))!;
        var batch = db.Model.FindEntityType(typeof(MatrixImportBatch))!;

        var codeIndex = Assert.Single(group.GetIndexes(), index =>
            index.Properties.Select(property => property.Name)
                .SequenceEqual(new[] { nameof(MatrixGroup.Code) }));
        Assert.True(codeIndex.IsUnique);
        Assert.True(string.IsNullOrWhiteSpace(codeIndex.GetFilter()));
        var matrixForeignKey = Assert.Single(matrix.GetForeignKeys(), foreignKey =>
            foreignKey.PrincipalEntityType.ClrType == typeof(MatrixGroup));
        Assert.True(matrixForeignKey.IsRequired);
        Assert.Equal(DeleteBehavior.NoAction, matrixForeignKey.DeleteBehavior);
        Assert.Equal("FK_SecurityMatrix_MatrixGroup_MatrixGroupId", matrixForeignKey.GetConstraintName());
        var batchForeignKey = Assert.Single(batch.GetForeignKeys(), foreignKey =>
            foreignKey.PrincipalEntityType.ClrType == typeof(MatrixGroup));
        Assert.True(batchForeignKey.IsRequired);
        Assert.Equal(DeleteBehavior.NoAction, batchForeignKey.DeleteBehavior);
        Assert.Equal("FK_MatrixImportBatch_MatrixGroup_MatrixGroupId", batchForeignKey.GetConstraintName());
        var batchMatrixForeignKey = Assert.Single(batch.GetForeignKeys(), foreignKey =>
            foreignKey.PrincipalEntityType.ClrType == typeof(SecurityMatrix));
        Assert.Equal(
            new[] { nameof(MatrixImportBatch.MatrixId), nameof(MatrixImportBatch.MatrixGroupId) },
            batchMatrixForeignKey.Properties.Select(property => property.Name));
        Assert.Equal(
            new[] { nameof(SecurityMatrix.Id), nameof(SecurityMatrix.MatrixGroupId) },
            batchMatrixForeignKey.PrincipalKey.Properties.Select(property => property.Name));
        Assert.True(batchMatrixForeignKey.IsRequired);
        Assert.Equal(DeleteBehavior.NoAction, batchMatrixForeignKey.DeleteBehavior);
        Assert.Equal("FK_MatrixImportBatch_SecurityMatrix_MatrixId_MatrixGroupId", batchMatrixForeignKey.GetConstraintName());
        Assert.Contains(matrix.GetIndexes(), index =>
            index.Properties.Select(property => property.Name).SequenceEqual(new[] { nameof(SecurityMatrix.MatrixGroupId) })
            && !index.IsUnique && string.IsNullOrWhiteSpace(index.GetFilter()));
        Assert.Contains(batch.GetIndexes(), index =>
            index.Properties.Select(property => property.Name).SequenceEqual(new[] { nameof(MatrixImportBatch.MatrixGroupId) })
            && !index.IsUnique && string.IsNullOrWhiteSpace(index.GetFilter()));
        Assert.Contains(batch.GetIndexes(), index =>
            index.Properties.Select(property => property.Name).SequenceEqual(new[]
            {
                nameof(MatrixImportBatch.MatrixId),
                nameof(MatrixImportBatch.MatrixGroupId)
            })
            && !index.IsUnique && string.IsNullOrWhiteSpace(index.GetFilter()));
        Assert.NotNull(typeof(SecurityMatrix).GetProperty(nameof(SecurityMatrix.MatrixGroup)));
        Assert.NotNull(typeof(MatrixImportBatch).GetProperty(nameof(MatrixImportBatch.MatrixGroup)));
        Assert.NotNull(matrix.FindNavigation(nameof(SecurityMatrix.MatrixGroup)));
        Assert.NotNull(batch.FindNavigation(nameof(MatrixImportBatch.MatrixGroup)));
        Assert.Null(typeof(MatrixGroup).GetProperty("IsActive"));
        Assert.Null(group.FindProperty("IsActive"));

        var policy = ModelActionExecutionPolicies.Find(
            ModelActionExecutionPolicies.MatrixGroupEntityType,
            ExecutionOperationTypes.Delete);
        Assert.NotNull(policy);
        Assert.Equal(ActionExecutionModes.Governed, policy!.Mode);
        Assert.Equal(0, policy.RequiredApprovalCount);
        Assert.Equal(ActionExecutionModes.All, policy.AllowedModes);

        var migration = File.ReadAllText(Path.Combine(
            FindRepositoryRoot(),
            "backend",
            "src",
            "SATAxis.Infrastructure",
            "Migrations",
            "20260731003703_SchemaChange001.cs"));
        var indexStart = migration.IndexOf("name: \"IX_MatrixGroup_Code\"", StringComparison.Ordinal);
        var indexEnd = migration.IndexOf("name: \"IX_MatrixGroup_Name\"", indexStart, StringComparison.Ordinal);
        Assert.True(indexStart >= 0 && indexEnd > indexStart);
        Assert.DoesNotContain("filter:", migration[indexStart..indexEnd], StringComparison.Ordinal);
        var groupTableStart = migration.IndexOf("name: \"MatrixGroup\"", StringComparison.Ordinal);
        var groupTableEnd = migration.IndexOf("name: \"MatrixImportBatch\"", groupTableStart, StringComparison.Ordinal);
        Assert.True(groupTableStart >= 0 && groupTableEnd > groupTableStart);
        Assert.DoesNotContain("IsActive", migration[groupTableStart..groupTableEnd], StringComparison.Ordinal);
        Assert.Contains("FK_SecurityMatrix_MatrixGroup_MatrixGroupId", migration, StringComparison.Ordinal);
        Assert.Contains("FK_MatrixImportBatch_MatrixGroup_MatrixGroupId", migration, StringComparison.Ordinal);
        Assert.Contains("FK_MatrixImportBatch_SecurityMatrix_MatrixId_MatrixGroupId", migration, StringComparison.Ordinal);
        Assert.Contains("AK_SecurityMatrix_Id_MatrixGroupId", migration, StringComparison.Ordinal);
        Assert.Contains("IX_SecurityMatrix_MatrixGroupId", migration, StringComparison.Ordinal);
        Assert.Contains("IX_MatrixImportBatch_MatrixGroupId", migration, StringComparison.Ordinal);
        Assert.Contains("IX_MatrixImportBatch_MatrixId_MatrixGroupId", migration, StringComparison.Ordinal);
    }

    [Fact]
    public async Task MatrixBoundaryStoresTheInternalGroupIdAndReturnsItsPublicReference()
    {
        await using var db = CreateDbContext();
        var group = CreateGroup("FRONTERA");
        db.MatrixGroups.Add(group);
        await db.SaveChangesAsync();
        var boundary = new MatrixPublicBoundaryService(db);

        var resolved = await boundary.ResolveMatrixWriteAsync(new SaveSecurityMatrixRequest(
            group.PublicId,
            "MATRIZ_FRONTERA",
            "Matriz de frontera",
            "Prueba de resolución",
            "ByUser",
            null,
            null,
            null,
            null,
            null,
            null,
            string.Empty));

        Assert.Equal(OperationStatus.Success, resolved.Status);
        Assert.Equal(group.Id, resolved.Value!.MatrixGroupId);
        db.SecurityMatrices.Add(resolved.Value);
        await db.SaveChangesAsync();

        var response = await boundary.ToMatrixResponseAsync(resolved.Value);
        Assert.Equal(group.PublicId, response.MatrixGroupId);
        Assert.Equal(group.Code, response.MatrixGroupCode);
    }

    [Fact]
    public async Task GovernedDeleteKeepsTheGroupEffectiveUntilExecution()
    {
        await using var db = CreateDbContext();
        var group = CreateGroup("GOBERNADO");
        db.MatrixGroups.Add(group);
        await db.SaveChangesAsync();
        var service = CreateService(db);

        const string reason = "Retirar el grupo sin uso";
        var requested = await service.DeleteAsync(group.PublicId, operationReason: reason);

        Assert.Equal(UseCaseHttpStatus.Created, requested.Status);
        Assert.False((await db.MatrixGroups.IgnoreQueryFilters().SingleAsync(x => x.Id == group.Id)).IsDeleted);
        await service.DecorateDeletionStateAsync(new[] { group });
        Assert.True(group.DeletionPending);
        Assert.NotNull(group.DeletionTaskId);
        Assert.Equal(OperationStatus.Conflict, (await service.UpdateAsync(group.PublicId, PutMatrixGroupRequest.From(group))).Status);

        var task = await db.ExecutionQueueItems.IgnoreQueryFilters()
            .SingleAsync(x => x.EntityType == ModelActionExecutionPolicies.MatrixGroupEntityType);
        using (var payload = System.Text.Json.JsonDocument.Parse(task.PayloadJson))
            Assert.Equal(reason, payload.RootElement.GetProperty("reason").GetString());
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        var applied = await service.ApplyDeleteByInternalIdAsync(group.Id, task.Id);
        Assert.Equal(UseCaseHttpStatus.Ok, applied.Status);
        db.ChangeTracker.Clear();

        var deleted = await db.MatrixGroups.IgnoreQueryFilters().SingleAsync(x => x.Id == group.Id);
        Assert.True(deleted.IsDeleted);
        Assert.Equal("GOBERNADO", deleted.Code);
        Assert.Equal(reason, (await db.AuditLogs.Where(x => x.Action == "Delete").OrderByDescending(x => x.Id).FirstAsync()).Justification);
    }

    [Fact]
    public async Task LiveMatricesAndOpenImportsBlockButTerminalHistoryIsPreserved()
    {
        await using var db = CreateDbContext();
        var group = CreateGroup("HISTORICO");
        db.MatrixGroups.Add(group);
        await db.SaveChangesAsync();
        var matrix = new SecurityMatrix
        {
            Id = 10001,
            MatrixGroupId = group.Id,
            Code = "MATRIZ_HISTORICA",
            Name = "Matriz histórica",
            Status = "Draft"
        };
        db.SecurityMatrices.Add(matrix);
        await db.SaveChangesAsync();
        var service = CreateService(db);

        Assert.Equal(UseCaseHttpStatus.Conflict, (await service.DeleteAsync(group.PublicId)).Status);
        Assert.Empty(await db.ExecutionQueueItems.IgnoreQueryFilters().ToListAsync());

        matrix.IsDeleted = true;
        var batch = new MatrixImportBatch
        {
            ImportNumber = "IMP-GRUPO-001",
            MatrixId = matrix.Id,
            MatrixGroupId = group.Id,
            FileName = "matrix.csv",
            Status = MatrixImportStatuses.Uploaded
        };
        db.MatrixImportBatches.Add(batch);
        await db.SaveChangesAsync();

        Assert.Equal(UseCaseHttpStatus.Conflict, (await service.DeleteAsync(group.PublicId)).Status);
        batch.Status = MatrixImportStatuses.Committed;
        batch.CommittedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();

        Assert.Equal(UseCaseHttpStatus.Created, (await service.DeleteAsync(group.PublicId)).Status);
        var task = await db.ExecutionQueueItems.IgnoreQueryFilters()
            .SingleAsync(x => x.EntityType == ModelActionExecutionPolicies.MatrixGroupEntityType);
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await service.ApplyDeleteByInternalIdAsync(group.Id, task.Id)).Status);
        db.ChangeTracker.Clear();

        var preservedMatrix = await db.SecurityMatrices.IgnoreQueryFilters().SingleAsync(x => x.Id == matrix.Id);
        var preservedBatch = await db.MatrixImportBatches.IgnoreQueryFilters().SingleAsync(x => x.Id == batch.Id);
        Assert.Equal(group.Id, preservedMatrix.MatrixGroupId);
        Assert.Equal(group.Id, preservedBatch.MatrixGroupId);
        Assert.False(preservedBatch.IsDeleted);

        var replacement = await service.CreateAsync(new MatrixGroup { Name = "Histórico" });
        Assert.Equal(OperationStatus.Success, replacement.Status);
        Assert.NotEqual(group.Code, replacement.Value!.Code);
    }

    private static MatrixGroupManagementService CreateService(SataxisDbContext db)
    {
        foreach (var operation in new[] { ExecutionOperationTypes.Create, ExecutionOperationTypes.UpdateAttributes })
            if (!db.ActionGovernancePolicies.Any(x => x.EntityType == nameof(MatrixGroup) && x.OperationType == operation))
                db.Add(new ActionGovernancePolicy { Code = "DIRECT_" + operation, Name = "Operación directa del fixture", EntityType = nameof(MatrixGroup),
                    OperationType = operation, ExecutionMode = ActionExecutionModes.Immediate, Status = GovernancePolicyStatuses.Active });
        db.SaveChanges();
        return new(db, new AccessChangeTaskApplicationService(db, new TestCurrentSysUserService()),
            new SATAxis.Infrastructure.Services.AuditWriter(db, new TestCurrentSysUserService(), Microsoft.Extensions.Logging.Abstractions.NullLogger<SATAxis.Infrastructure.Services.AuditWriter>.Instance));
    }

    private static MatrixGroup CreateGroup(string code)
    {
        return new()
        {
            Code = code,
            Name = code,
            Description = "Grupo de prueba",
            RowVersion = new byte[8],
            SortOrder = 1
        };
    }

    private static SataxisDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase($"matrix-group-lifecycle-{Guid.NewGuid():N}")
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new SataxisDbContext(options, new TestCurrentSysUserService());
    }

    private static string FindRepositoryRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            if (Directory.Exists(Path.Combine(current.FullName, "backend"))
                && Directory.Exists(Path.Combine(current.FullName, "frontend"))) return current.FullName;
            current = current.Parent;
        }
        throw new DirectoryNotFoundException("No se encontró la raíz del repositorio.");
    }

    private sealed class TestCurrentSysUserService : ICurrentSysUserService
    {
        public Guid? SysUserPublicId { get; } = Guid.NewGuid();
        public string Username => "prueba-grupos-matrix";
        public IReadOnlyList<string> Roles => new[] { "SUPER_ADMIN" };
        public string IpAddress => "127.0.0.1";
        public string UserAgent => "Prueba automatizada";
        public string CorrelationId => "matrix-group-lifecycle-test";
        public string RequestPath => "/tests/matrix-group-lifecycle";
        public string HttpMethod => "DELETE";
    }
}
