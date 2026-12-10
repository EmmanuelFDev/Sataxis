using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.DynamicQueries;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class AccessReconciliationPlatformContextSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task MatrixResultsKeepTheEvaluatedPlatformWithoutCaptureAndAfterCatalogRetirement()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);

        await using (var db = fixture.CreateContext())
        {
            var run = await db.AccessReconciliationRuns.SingleAsync(x => x.PublicId == seed.RunPublicId);
            await new AccessReconciliationEngine(db).ExecuteAsync(
                run, run.SecurityMatrixId, run.SecurityMatrixVersionId, null, default);
        }

        await using (var db = fixture.CreateContext())
        {
            var results = await db.AccessReconciliationResults.AsNoTracking()
                .Include(x => x.SecurityMatrixRow).OrderBy(x => x.SecurityMatrixRow!.RowNumber).ToListAsync();
            Assert.Equal(4, results.Count);
            Assert.Empty(await db.ConnectorRuns.ToListAsync());
            Assert.Empty(await db.DetectedTechnicalAccesses.ToListAsync());
            Assert.All(results, result =>
            {
                Assert.Null(result.DetectedTechnicalAccessId);
                Assert.Null(result.AccountId);
            });

            // El destino inactivo no se resolvió: queda el contexto declarado por la fila.
            Assert.Equal("ConfigurationConflict", results[0].ResultType);
            Assert.Equal(seed.PlatformId, results[0].TechnicalPlatformId);
            Assert.Null(results[0].TechnicalPermissionId);

            // La fila declara B, pero el objetivo resuelto pertenece a A. El resultado
            // conserva A y la fila mantiene B para que el conflicto siga siendo explicable.
            Assert.Equal("ConfigurationConflict", results[1].ResultType);
            Assert.Equal(seed.OtherPlatformId, results[1].SecurityMatrixRow!.TechnicalPlatformId);
            Assert.Equal(seed.PlatformId, results[1].TechnicalPlatformId);
            Assert.Equal(seed.PermissionId, results[1].TechnicalPermissionId);

            Assert.Equal("NotEvaluable", results[2].ResultType);
            Assert.Equal(seed.PlatformId, results[2].TechnicalPlatformId);
            Assert.Equal(seed.PermissionId, results[2].TechnicalPermissionId);

            // No inventar una Plataforma para una fila sin contexto ni objetivo resoluble.
            Assert.Equal("ConfigurationConflict", results[3].ResultType);
            Assert.Null(results[3].TechnicalPlatformId);
            Assert.Null(results[3].TechnicalPermissionId);
            Assert.Equal(3L, (await QueryAsync(db, seed.PlatformPublicId)).PaginationInfo.RecordCount);
            Assert.Equal(0L, (await QueryAsync(db, seed.OtherPlatformPublicId)).PaginationInfo.RecordCount);
            Assert.Equal(1L, (await QueryAsync(db, null)).PaginationInfo.RecordCount);

            var publicResults = await new AccessReconciliationService(db, PartialUpdateSqlFixture.Audit(db))
                .GetPublicResultsAsync(seed.RunPublicId);
            Assert.Equal(4, publicResults.Count);
            Assert.Equal(3, publicResults.Count(x => x.TechnicalPlatformId == seed.PlatformPublicId));
            Assert.Single(publicResults, x => x.TechnicalPlatformId is null);

            // Baja controlada del catálogo en el fixture: se verifica la lectura histórica,
            // no el flujo administrativo que autoriza y ejecuta esa baja.
            (await db.TechnicalPermissions.SingleAsync(x => x.Id == seed.PermissionId)).IsDeleted = true;
            (await db.Connectors.SingleAsync(x => x.Id == seed.ConnectorId)).IsDeleted = true;
            (await db.TechnicalConnections.SingleAsync(x => x.Id == seed.ConnectionId)).IsDeleted = true;
            await db.SaveChangesAsync();
        }

        await using (var db = fixture.CreateContext())
        {
            var visible = await QueryAsync(db, seed.PlatformPublicId);
            Assert.Equal(3L, visible.PaginationInfo.RecordCount);
            Assert.All(visible.Records, row =>
            {
                Assert.Equal(seed.PlatformPublicId, row["technicalPlatformId"]);
                Assert.Null(row["technicalPermissionId"]);
            });
            var historical = await QueryAsync(db, seed.PlatformPublicId, includeDeletedReferences: true);
            Assert.Equal(3L, historical.PaginationInfo.RecordCount);
            Assert.Equal(2, historical.Records.Count(x => Equals(x["technicalPermissionId"], seed.PermissionPublicId)));
            (await db.TechnicalPlatforms.SingleAsync(x => x.Id == seed.PlatformId)).IsDeleted = true;
            await db.SaveChangesAsync();
        }

        await using (var db = fixture.CreateContext())
        {
            Assert.Equal(0L, (await QueryAsync(db, seed.PlatformPublicId)).PaginationInfo.RecordCount);
            Assert.Equal(3L, (await QueryAsync(db, seed.PlatformPublicId, includeDeletedReferences: true))
                .PaginationInfo.RecordCount);
            Assert.Equal(3, await db.AccessReconciliationResults.CountAsync(x => x.TechnicalPlatformId == seed.PlatformId));
        }
    }

    private static Task<DynamicEntitySearchResult> QueryAsync(
        SataxisDbContext db, Guid? platform, bool includeDeletedReferences = false) =>
        new DynamicEntityQueryService<AccessReconciliationResult>(db, new DynamicEntityQueryOptions(), [])
            .SearchAsync<AccessReconciliationResultDynamicQueryDto>(new EntityGetManyDto
            {
                Fields = ["technicalPlatformId", "technicalPermissionId", "resultType"],
                Filter = new QueryFilterGroupDto { Filters = [new QueryFilterParamDto
                {
                    Field = "technicalPlatformId", Operator = QueryFilterOperator.EQUAL,
                    Value = JsonSerializer.SerializeToElement(platform)
                }] },
                Order = [new() { Field = "resultType", Direction = QueryOrderDirection.ASC }],
                Pagination = new QueryPaginationDto { Page = 1, Size = 20 }, GetPaginationInfo = true,
                IncludeDeletedReferencedEntities = includeDeletedReferences
            });

    private static async Task<Seed> SeedAsync(PartialUpdateSqlFixture fixture)
    {
        await using var db = fixture.CreateContext();
        var platform = new TechnicalPlatform { Code = "PLATAFORMA_A", Name = "Plataforma A" };
        var other = new TechnicalPlatform { Code = "PLATAFORMA_B", Name = "Plataforma B" };
        var application = new BusinessApplication { Code = "APLICACION", Name = "Aplicación de prueba" };
        var group = new MatrixGroup { Code = "GRUPO", Name = "Grupo de prueba" };
        db.AddRange(platform, other, application, group);
        await db.SaveChangesAsync();

        var connection = new TechnicalConnection { Code = "CONEXION_A", Name = "Conexión A", Type = "SqlServer", TechnicalPlatformId = platform.Id };
        var otherConnection = new TechnicalConnection { Code = "CONEXION_B", Name = "Conexión B", Type = "SqlServer", TechnicalPlatformId = other.Id };
        var matrix = new SecurityMatrix { Code = "MATRIZ", Name = "Matriz de prueba", MatrixGroupId = group.Id };
        db.AddRange(connection, otherConnection, matrix);
        await db.SaveChangesAsync();
        var matrixPublicId = matrix.PublicId;
        db.ChangeTracker.Clear();
        var matrixId = await db.SecurityMatrices.Where(x => x.PublicId == matrixPublicId).Select(x => x.Id).SingleAsync();
        Assert.True(matrixId > 0);

        var connector = new Connector { Code = "CONECTOR_A", Name = "Conector A", TechnicalConnectionId = connection.Id };
        var otherConnector = new Connector { Code = "CONECTOR_B", Name = "Conector B", TechnicalConnectionId = otherConnection.Id };
        var resource = new TechnicalAccessResource { Code = "RECURSO_A", TechnicalConnectionId = connection.Id, BusinessApplicationId = application.Id, ExternalReference = "A" };
        var otherResource = new TechnicalAccessResource { Code = "RECURSO_B", TechnicalConnectionId = otherConnection.Id, BusinessApplicationId = application.Id, ExternalReference = "B" };
        var version = new SecurityMatrixVersion { SecurityMatrixId = matrixId, VersionNumber = 1, Status = SecurityMatrixVersionStatuses.Approved };
        db.AddRange(connector, otherConnector, resource, otherResource, version);
        await db.SaveChangesAsync();

        var permission = new TechnicalPermission { Code = "PERMISO_A", Name = "Permiso A", BusinessApplicationId = application.Id, ConnectorId = connector.Id, TechnicalAccessResourceId = resource.Id, Status = "Active" };
        var inactive = new TechnicalPermission { Code = "PERMISO_B", Name = "Permiso B inactivo", BusinessApplicationId = application.Id, ConnectorId = otherConnector.Id, TechnicalAccessResourceId = otherResource.Id, Status = "Inactive" };
        var run = new AccessReconciliationRun { RunNumber = "REC-CONTEXTO", SecurityMatrixId = matrixId, SecurityMatrixVersionId = version.Id, Status = "Running" };
        db.AddRange(permission, inactive, run);
        await db.SaveChangesAsync();
        db.AddRange(
            new SecurityMatrixRow { SecurityMatrixVersionId = version.Id, RowNumber = 1, TechnicalPlatformId = platform.Id, TechnicalPermissionId = inactive.Id, ExpectedAccessType = "Required", Status = "Active" },
            new SecurityMatrixRow { SecurityMatrixVersionId = version.Id, RowNumber = 2, TechnicalPlatformId = other.Id, TechnicalPermissionId = permission.Id, ExpectedAccessType = "Required", Status = "Active" },
            new SecurityMatrixRow { SecurityMatrixVersionId = version.Id, RowNumber = 3, TechnicalPlatformId = platform.Id, TechnicalPermissionId = permission.Id, ExpectedAccessType = "Required", Status = "Active" },
            new SecurityMatrixRow { SecurityMatrixVersionId = version.Id, RowNumber = 4, TechnicalPermissionId = inactive.Id, ExpectedAccessType = "Required", Status = "Active" });
        await db.SaveChangesAsync();
        return new Seed(platform.Id, platform.PublicId, other.Id, other.PublicId, connection.Id, connector.Id,
            permission.Id, permission.PublicId, run.PublicId);
    }

    private sealed record Seed(long PlatformId, Guid PlatformPublicId, long OtherPlatformId,
        Guid OtherPlatformPublicId, long ConnectionId, long ConnectorId, long PermissionId,
        Guid PermissionPublicId, Guid RunPublicId);
}
