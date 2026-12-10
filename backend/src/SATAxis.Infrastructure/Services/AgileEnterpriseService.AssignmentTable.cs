using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Data.Common;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using SATAxis.Application.Agile;
using SATAxis.Application.Operations;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class AgileEnterpriseService
{
    private const string AssignmentContextJoins = """
        LEFT JOIN sataxis.AgileSquad s ON a.StructureType=N'Squad' AND s.Id=a.SquadId AND s.IsDeleted=0
        LEFT JOIN sataxis.AgileTribe st ON st.Id=s.TribeId AND st.IsDeleted=0
        LEFT JOIN sataxis.AgileTribe t ON a.StructureType=N'Tribe' AND t.Id=a.TribeId AND t.IsDeleted=0
        LEFT JOIN sataxis.AgileChapter ch ON a.StructureType=N'Chapter' AND ch.Id=a.ChapterId AND ch.IsDeleted=0
        LEFT JOIN sataxis.AgileGuild g ON a.StructureType=N'Guild' AND g.Id=a.GuildId AND g.IsDeleted=0
        LEFT JOIN sataxis.AgileStructureRoleConfiguration cfg ON cfg.StructureType=a.StructureType AND cfg.AgileRoleId=a.AgileRoleId
            AND cfg.StructureId=COALESCE(s.Id,t.Id,ch.Id,g.Id) AND cfg.IsDeleted=0
        """;

    private const string AssignmentContextColumns = """
        ar.Status RoleStatus,ar.ValidFrom RoleValidFrom,ar.ValidTo RoleValidTo,
        cfg.Status ConfigurationStatus,cfg.ValidFrom ConfigurationValidFrom,cfg.ValidTo ConfigurationValidTo,
        CASE a.StructureType WHEN N'Squad' THEN s.Status WHEN N'Tribe' THEN t.Status WHEN N'Chapter' THEN ch.Status WHEN N'Guild' THEN g.Status END StructureStatus,
        CASE WHEN a.StructureType=N'Squad' THEN st.Status ELSE N'' END ParentStatus,
        COALESCE(s.StartDate,t.StartDate) StructureStartDate,COALESCE(s.EndDate,t.EndDate) StructureEndDate,
        st.StartDate ParentStartDate,st.EndDate ParentEndDate
        """;

    private static readonly HashSet<string> ClosedAssignmentDisplayStatuses = new(StringComparer.OrdinalIgnoreCase)
    {
        "removido", "removed", "cancelado", "cancelled", "inactive", "inactivo", "inactiva", "finalizada",
        "finalizado", "vencida", "vencido", "expired", "closed", "cerrado", "cerrada"
    };

    private sealed class AssignmentTableReadContext(PersonAgileAssignmentTableRequest request, DateTimeOffset instant)
    {
        internal PersonAgileAssignmentTableRequest Request { get; } = request;
        internal DateTimeOffset Instant { get; } = instant;
        internal PersonAgileAssignmentBucketCounts Counts { get; set; } = new(0, 0, 0);
        internal DateTimeOffset? NextValidityBoundary { get; set; }
    }

    public Task<PersonAgileAssignmentTablePage> SearchPersonAgileRoleAssignmentsTableAsync(
        PersonAgileAssignmentTableRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        Validator.ValidateObject(request, new ValidationContext(request), validateAllProperties: true);
        if (!_db.Database.IsSqlServer()) throw new InvalidOperationException("La tabla de asignaciones requiere SQL Server.");
        return SataxisEfTransaction.ExecuteReadOnlyAsync(_db, async token =>
        {
            using var scope = new ReportReadScope();
            var read = new AssignmentTableReadContext(request, ReportReadScope.EffectiveAt!.Value);
            var page = await SearchPersonAgileRoleAssignmentsCoreAsync(request.PersonId, request.StructureType,
                request.StructureId, request.Search, request.Page, request.PageSize, null, token,
                request.SortBy, request.SortDir, request.AgileRoleId, tableRead: read);
            return new PersonAgileAssignmentTablePage(page.Items, page.Total, page.Page, page.PageSize,
                read.Counts, read.NextValidityBoundary);
        }, ct, _db.Database.CurrentTransaction?.GetDbTransaction().IsolationLevel ?? IsolationLevel.Snapshot);
    }

    private sealed class AssignmentBucketSelection(AgileEnterpriseService service, string table) : IAsyncDisposable
    {
        internal string Table { get; } = table;
        public async ValueTask DisposeAsync()
        {
            try
            {
                await using var command = service._db.Database.GetDbConnection().CreateCommand();
                command.Transaction = service._db.Database.CurrentTransaction?.GetDbTransaction();
                command.CommandTimeout = 5; command.CommandText = "DROP TABLE IF EXISTS " + Table;
                await command.ExecuteNonQueryAsync(CancellationToken.None);
            }
            catch (Exception error) when (error is DbException or InvalidOperationException)
            { /* El rollback o cierre de sesión retira la temporal; conservar el error de lectura original. */ }
        }
    }

    private async Task<AssignmentBucketSelection> PrepareAssignmentBucketsAsync(string from, string where,
        Dictionary<string, object?> parameters, AssignmentTableReadContext read, CancellationToken ct)
    {
        var table = "[#AgileAssignmentBuckets_" + Guid.NewGuid().ToString("N") + "]";
        var selection = new AssignmentBucketSelection(this, table);
        try
        {
            // Sin parámetros: la temporal debe vivir en la sesión, fuera del RPC.
            await AgileRawSqlStore.ExecuteAsync(_db, $"CREATE TABLE {table}(Id bigint NOT NULL PRIMARY KEY,Bucket nvarchar(16) NOT NULL,Boundary datetimeoffset NULL);", ct);
            using var batch = new DataTable();
            batch.Columns.Add("Id", typeof(long)); batch.Columns.Add("Bucket", typeof(string)); batch.Columns.Add("Boundary", typeof(DateTimeOffset));
            using var copy = new SqlBulkCopy((SqlConnection)_db.Database.GetDbConnection(), SqlBulkCopyOptions.Default,
                (SqlTransaction?)_db.Database.CurrentTransaction?.GetDbTransaction())
            { DestinationTableName = table, EnableStreaming = true, BatchSize = 512, BulkCopyTimeout = 120 };
            foreach (DataColumn column in batch.Columns) copy.ColumnMappings.Add(column.ColumnName, column.ColumnName);
            long cursor = 0; var size = 512;
            while (true)
            {
                using var budget = ReportReadBudget.Begin();
                List<Dictionary<string, object?>> rows;
                IReadOnlyDictionary<long, IReadOnlyList<GovernedOperationSummaryDto>> governed;
                try
                {
                    var args = parameters.ToDictionary(pair => pair.Key, pair => pair.Value);
                    if (!args.TryAdd("@assignmentBucketCursor", cursor) || !args.TryAdd("@assignmentBucketSize", size))
                        throw new InvalidOperationException("El filtro ocupa un parámetro reservado de la tabla de asignaciones.");
                    rows = await AgileRawSqlStore.QueryAsync(_db, $"""
                        SELECT TOP(@assignmentBucketSize) a.Id InternalId,a.PublicId Id,a.Status,a.StartDate,a.EndDate,
                            a.RemovalRequestedAt,a.RemovalCompletedAt,COALESCE(removalTask.Status,N'') ExecutionQueueItemStatus,
                            {AssignmentContextColumns}
                        FROM {from}
                        {AssignmentContextJoins}
                        WHERE {where} AND a.Id>@assignmentBucketCursor ORDER BY a.Id;
                        """, ct, args);
                    if (rows.Count == 0) break;
                    governed = await GovernedOperationSummaryQuery.LatestByEntityAsync(_db, "PersonAgileRoleAssignment",
                        rows.ToDictionary(row => ReadLong(row, "InternalId"), row => ReadGuid(row, "Id")), ct);
                }
                catch (InvalidOperationException) when (budget.WindowExceeded && size > 1)
                { size = Math.Max(1, size / 2); continue; }
                foreach (var row in rows)
                {
                    var id = ReadLong(row, "InternalId");
                    var effective = ReadAssignmentEffectiveValidity(row);
                    var bucket = AssignmentDisplayBucket(row, effective, governed.GetValueOrDefault(id) ?? [], read.Instant);
                    DateTimeOffset? boundary = null;
                    foreach (var candidate in new[] { ReadDate(row, "StartDate"), ReadDate(row, "EndDate"), effective?.ValidFrom, effective?.ValidTo })
                        if (candidate > read.Instant && (!boundary.HasValue || candidate < boundary)) boundary = candidate;
                    batch.Rows.Add(id, bucket, boundary.HasValue ? boundary.Value : DBNull.Value);
                }
                await copy.WriteToServerAsync(batch, ct); batch.Clear();
                cursor = ReadLong(rows[^1], "InternalId");
                if (rows.Count < size) break;
                if (budget.HasSpareCapacity) size = Math.Min(512, size * 2);
            }
            var totals = (await AgileRawSqlStore.QueryAsync(_db, $"""
                SELECT COALESCE(SUM(CASE WHEN Bucket=N'current' THEN CONVERT(bigint,1) ELSE 0 END),0) CurrentCount,
                    COALESCE(SUM(CASE WHEN Bucket=N'scheduled' THEN CONVERT(bigint,1) ELSE 0 END),0) ScheduledCount,
                    COALESCE(SUM(CASE WHEN Bucket=N'history' THEN CONVERT(bigint,1) ELSE 0 END),0) HistoryCount,
                    MIN(Boundary) NextBoundary FROM {table};
                """, ct)).Single();
            read.Counts = new(checked((int)ReadLong(totals, "CurrentCount")), checked((int)ReadLong(totals, "ScheduledCount")),
                checked((int)ReadLong(totals, "HistoryCount")));
            read.NextValidityBoundary = ReadDate(totals, "NextBoundary");
            return selection;
        }
        catch { await selection.DisposeAsync(); throw; }
    }

    private static string AssignmentDisplayBucket(IReadOnlyDictionary<string, object?> row, AgileValidityPeriod? effective,
        IReadOnlyList<GovernedOperationSummaryDto> operations, DateTimeOffset instant)
    {
        var removal = ReadDate(row, "RemovalRequestedAt").HasValue && !ReadDate(row, "RemovalCompletedAt").HasValue
            && ReadString(row, "ExecutionQueueItemStatus") is not ("Cancelled" or "Rejected");
        if (operations.Any(operation => operation.BlocksEntityOperations) || removal) return "current";
        if (ClosedAssignmentDisplayStatuses.Contains(ReadString(row, "Status").Trim())
            || effective is not AgileValidityPeriod range || !range.HasOverlap) return "history";
        if (range.ValidTo <= instant) return "history";
        return range.ValidFrom > instant ? "scheduled" : "current";
    }
}
