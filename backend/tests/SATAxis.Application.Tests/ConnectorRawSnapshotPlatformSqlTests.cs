using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.DynamicQueries;

namespace SATAxis.Application.Tests;

public sealed class ConnectorRawSnapshotPlatformSqlTests
{
    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public async Task SnapshotPlatformRemainsQueryableWithoutItsOwnColumnOrForeignKey()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        long firstConnectionId;
        long firstRunId;
        Guid firstPlatformId;
        Guid secondPlatformId;
        await using (var db = fixture.CreateContext())
        {
            Assert.False(db.Database.HasPendingModelChanges());
            Assert.Equal(0, await db.Database.SqlQueryRaw<int>("""
                SELECT COUNT(*) AS [Value] FROM sys.columns
                WHERE object_id = OBJECT_ID(N'sataxis.ConnectorRawSnapshot') AND name = N'TechnicalPlatformId'
                """).SingleAsync());
            Assert.Equal(0, await db.Database.SqlQueryRaw<int>("""
                SELECT COUNT(*) AS [Value] FROM sys.foreign_keys
                WHERE parent_object_id = OBJECT_ID(N'sataxis.ConnectorRawSnapshot')
                  AND referenced_object_id = OBJECT_ID(N'sataxis.TechnicalPlatform')
                """).SingleAsync());
            Assert.Equal(1, await db.Database.SqlQueryRaw<int>("""
                SELECT COUNT(*) AS [Value] FROM sys.foreign_keys
                WHERE name = N'FK_ConnectorRawSnapshot_ConnectorRun' AND is_disabled = 0 AND is_not_trusted = 0
                """).SingleAsync());

            var first = new TechnicalPlatform { Code = "PLATAFORMA_A", Name = "Plataforma A" };
            var second = new TechnicalPlatform { Code = "PLATAFORMA_B", Name = "Plataforma B" };
            db.AddRange(first, second);
            await db.SaveChangesAsync();
            firstPlatformId = first.PublicId;
            secondPlatformId = second.PublicId;

            var connectionA = new TechnicalConnection { Code = "CONEXION_A", Name = "Conexión A", Type = "SqlServer", TechnicalPlatformId = first.Id };
            var connectionB = new TechnicalConnection { Code = "CONEXION_B", Name = "Conexión B", Type = "SqlServer", TechnicalPlatformId = second.Id };
            db.AddRange(connectionA, connectionB);
            await db.SaveChangesAsync();
            firstConnectionId = connectionA.Id;
            Assert.True(firstConnectionId > 0);

            var connectorA = new Connector { Code = "CONECTOR_A", Name = "Conector A", TechnicalConnectionId = connectionA.Id };
            var connectorB = new Connector { Code = "CONECTOR_B", Name = "Conector B", TechnicalConnectionId = connectionB.Id };
            db.AddRange(connectorA, connectorB);
            await db.SaveChangesAsync();
            var runA = new ConnectorRun { RunNumber = "EJECUCION_A", ConnectorId = connectorA.Id, TechnicalConnectionId = connectionA.Id, TechnicalPlatformId = first.Id };
            db.Add(runA);
            await db.SaveChangesAsync();
            // Sólo el fixture modifica la pertenencia. La evidencia de A queda fija.
            connectionA.TechnicalPlatformId = second.Id;
            await db.SaveChangesAsync();
            var runB = new ConnectorRun { RunNumber = "EJECUCION_B", ConnectorId = connectorA.Id, TechnicalConnectionId = connectionA.Id, TechnicalPlatformId = second.Id };
            db.Add(runB);
            await db.SaveChangesAsync();
            firstRunId = runA.Id;
            Assert.True(firstRunId > 0);
            db.AddRange(
                new ConnectorRawSnapshot { ConnectorRunId = runA.Id, SourceType = "SqlAccessInventory", Hash = "A1", RecordCount = 100000 },
                new ConnectorRawSnapshot { ConnectorRunId = runA.Id, SourceType = "SqlAccessInventory", Hash = "A2", RecordCount = 200000 },
                new ConnectorRawSnapshot { ConnectorRunId = runB.Id, SourceType = "SqlAccessInventory", Hash = "B1", RecordCount = 300000 });
            await db.SaveChangesAsync();
        }

        await using (var db = fixture.CreateContext())
        {
            var firstPage = await QueryAsync(db, firstPlatformId, page: 1);
            var secondPage = await QueryAsync(db, firstPlatformId, page: 2);
            Assert.Equal(2L, firstPage.PaginationInfo.RecordCount);
            Assert.Equal(2L, firstPage.PaginationInfo.PageCount);
            Assert.Equal("A1", Assert.Single(firstPage.Records)["hash"]);
            Assert.Equal("A2", Assert.Single(secondPage.Records)["hash"]);
            Assert.Equal(firstPlatformId, Assert.Single(firstPage.Records)["technicalPlatformId"]);
            Assert.Equal(1L, (await QueryAsync(db, secondPlatformId)).PaginationInfo.RecordCount);

            var all = await Service(db).SearchAsync<ConnectorRawSnapshotDynamicQueryDto>(new EntityGetManyDto
            {
                Fields = ["technicalPlatformId", "hash"],
                Order = [new() { Field = "technicalPlatformId", Direction = QueryOrderDirection.ASC }, new() { Field = "hash", Direction = QueryOrderDirection.ASC }],
                GetPaginationInfo = true
            });
            Assert.Equal(3, all.Records.Count);
            Assert.Equal(2, all.Records.Count(row => Equals(row["technicalPlatformId"], firstPlatformId)));
            Assert.All(all.Records, row => Assert.Equal(2, row.Count));

            (await db.ConnectorRuns.SingleAsync(run => run.Id == firstRunId)).IsDeleted = true;
            (await db.TechnicalConnections.SingleAsync(connection => connection.Id == firstConnectionId)).IsDeleted = true;
            await db.SaveChangesAsync();
        }

        await using (var db = fixture.CreateContext())
        {
            Assert.Equal(2L, (await QueryAsync(db, firstPlatformId)).PaginationInfo.RecordCount);
            var result = await Service(db).SearchAsync<ConnectorRawSnapshotDynamicQueryDto>(new EntityGetManyDto());
            Assert.Equal(3, result.Records.Count);
            Assert.All(result.Records, row =>
            {
                Assert.DoesNotContain("contentJson", row.Keys);
                Assert.DoesNotContain("connectorRun", row.Keys);
                Assert.DoesNotContain("technicalConnection", row.Keys);
                Assert.DoesNotContain("technicalPlatform", row.Keys);
            });
            (await db.TechnicalPlatforms.SingleAsync(platform => platform.PublicId == firstPlatformId)).IsDeleted = true;
            await db.SaveChangesAsync();
        }

        await using (var db = fixture.CreateContext())
        {
            Assert.Equal(0L, (await QueryAsync(db, firstPlatformId)).PaginationInfo.RecordCount);
            Assert.Equal(2L, (await QueryAsync(db, null)).PaginationInfo.RecordCount);
            Assert.Equal(2L, (await QueryAsync(db, firstPlatformId, includeDeletedReferences: true)).PaginationInfo.RecordCount);
            (await db.ConnectorRawSnapshots.SingleAsync(snapshot => snapshot.Hash == "A1")).IsDeleted = true;
            await db.SaveChangesAsync();
        }

        await using (var db = fixture.CreateContext())
        {
            Assert.Equal(1L, (await QueryAsync(db, firstPlatformId, includeDeletedReferences: true)).PaginationInfo.RecordCount);
            Assert.Equal(2L, (await QueryAsync(db, firstPlatformId, includeDeletedReferences: true, includeDeleted: true)).PaginationInfo.RecordCount);
        }
    }

    private static DynamicEntityQueryService<ConnectorRawSnapshot> Service(SataxisDbContext db) =>
        new(db, new DynamicEntityQueryOptions { MaximumExplicitExpands = 1 }, []);

    private static Task<DynamicEntitySearchResult> QueryAsync(
        SataxisDbContext db, Guid? platformId, int page = 1,
        bool includeDeletedReferences = false, bool includeDeleted = false) =>
        Service(db).SearchAsync<ConnectorRawSnapshotDynamicQueryDto>(new EntityGetManyDto
        {
            Filter = new QueryFilterGroupDto
            {
                Filters = [new QueryFilterParamDto
                {
                    Field = "technicalPlatformId", Operator = QueryFilterOperator.EQUAL,
                    Value = JsonSerializer.SerializeToElement(platformId)
                }]
            },
            Fields = ["technicalPlatformId", "hash", "recordCount"],
            Order = [new() { Field = "hash", Direction = QueryOrderDirection.ASC }],
            Pagination = new QueryPaginationDto { Page = page, Size = 1 },
            GetPaginationInfo = true,
            IncludeDeletedReferencedEntities = includeDeletedReferences,
            IncludeDeleted = includeDeleted
        });
}
