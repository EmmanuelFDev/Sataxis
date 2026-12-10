using SATAxis.Infrastructure.Persistence;
using SATAxis.Application.Agile;

namespace SATAxis.Infrastructure.Services;

public sealed partial class AgileEnterpriseService
{
    private sealed record OverviewKey(string Kind, long InternalId, Guid PublicId, string ParentKey);
    private sealed record OverviewKeyPage(IReadOnlyList<OverviewKey> Keys, int Page, int Total, int Active);

    private async Task<OverviewKeyPage> ReadOverviewKeyPageAsync(string? search, string? status, string? kind,
        string? sortBy, string? sortDir, int page, int size, CancellationToken ct)
    {
        // Conservar el enlace histórico por nombre de Tribe y su primer Código/Id.
        // Sólo se leen claves para elegir raíces; el DTO canónico se hidrata después.
        const string source = """
            WITH Structures AS (
                SELECT Id InternalId,PublicId,N'Tribe' Kind,Code,Name,Status,N'' ParentName
                FROM sataxis.AgileTribe WHERE IsDeleted=0
                UNION ALL SELECT s.Id,s.PublicId,N'Squad',s.Code,s.Name,s.Status,COALESCE(t.Name,N'')
                FROM sataxis.AgileSquad s LEFT JOIN sataxis.AgileTribe t ON t.Id=s.TribeId AND t.IsDeleted=0 WHERE s.IsDeleted=0
                UNION ALL SELECT Id,PublicId,N'Chapter',Code,Name,Status,N'' FROM sataxis.AgileChapter WHERE IsDeleted=0
                UNION ALL SELECT Id,PublicId,N'Guild',Code,Name,Status,N'' FROM sataxis.AgileGuild WHERE IsDeleted=0
            ), Filtered AS (
                SELECT * FROM Structures WHERE (@status=N'' OR Status=@status)
                    AND (@search=N'' OR Code COLLATE Modern_Spanish_100_CI_AI LIKE N'%'+@search+N'%'
                        OR Name COLLATE Modern_Spanish_100_CI_AI LIKE N'%'+@search+N'%')
            ), FirstTribe AS (
                SELECT *,ROW_NUMBER() OVER(PARTITION BY UPPER(Name) COLLATE Latin1_General_100_BIN2+NCHAR(31)
                    ORDER BY Name,Code,InternalId) AS ordinal FROM Filtered WHERE Kind=N'Tribe'
            ), Related AS (
                SELECT s.*,t.PublicId ParentPublicId FROM Filtered s LEFT JOIN FirstTribe t ON s.Kind=N'Squad' AND t.ordinal=1
                    AND UPPER(s.ParentName) COLLATE Latin1_General_100_BIN2+NCHAR(31)=UPPER(t.Name) COLLATE Latin1_General_100_BIN2+NCHAR(31)
            ), Included AS (
                SELECT * FROM Related WHERE @kind=N'' OR Kind=@kind
                    OR (@kind=N'Tribe' AND Kind=N'Squad' AND ParentPublicId IS NOT NULL)
            ), Roots AS (
                SELECT node.* FROM Included node WHERE ParentPublicId IS NULL
                    OR NOT EXISTS(SELECT 1 FROM Included parent WHERE parent.Kind=N'Tribe' AND parent.PublicId=node.ParentPublicId)
            )
            """;
        var canonicalKind = string.IsNullOrWhiteSpace(kind) ? ""
            : AgileStructureKinds.All.FirstOrDefault(value => value.Equals(kind, StringComparison.OrdinalIgnoreCase)) ?? "__unknown";
        var parameters = Params(("@search", search?.Trim() ?? ""), ("@status", NormalizeStatusFilter(status)), ("@kind", canonicalKind));
        var counts = (await AgileRawSqlStore.QueryAsync(_db, source + """
            SELECT (SELECT COUNT_BIG(1) FROM Roots) Total,
                (SELECT COUNT_BIG(1) FROM Included WHERE Status IN(N'Activo',N'Active')) Active;
            """, ct, parameters)).Single();
        var total = checked((int)ReadLong(counts, "Total"));
        var active = checked((int)ReadLong(counts, "Active"));
        page = Math.Clamp(page, 1, Math.Max(1, (int)Math.Ceiling(total / (double)size)));
        if (total == 0) return new([], page, total, active);
        var direction = string.Equals(sortDir, "desc", StringComparison.OrdinalIgnoreCase) ? "DESC" : "ASC";
        const string nameOrder = "UPPER(Name) COLLATE Latin1_General_100_BIN2";
        var primary = string.Equals(sortBy, "kind", StringComparison.OrdinalIgnoreCase)
            ? "CASE Kind WHEN N'Tribe' THEN 0 WHEN N'Squad' THEN 1 WHEN N'Chapter' THEN 2 ELSE 3 END"
            : sortBy?.Trim().ToLowerInvariant() switch
        {
            "status" => "UPPER(Status) COLLATE Latin1_General_100_BIN2",
            _ => nameOrder
        };
        var order = primary + " " + direction + (primary == nameOrder ? "" : "," + nameOrder) + ","
            + "UPPER(Kind+N':'+CONVERT(nvarchar(36),PublicId)) COLLATE Latin1_General_100_BIN2";
        parameters["@offset"] = (page - 1) * size; parameters["@take"] = size;
        var keys = await AgileRawSqlStore.QueryAsync(_db, source + $"""
            , PageRoots AS (SELECT Kind,PublicId FROM Roots ORDER BY {order} OFFSET @offset ROWS FETCH NEXT @take ROWS ONLY)
            SELECT node.* FROM Included node WHERE EXISTS(SELECT 1 FROM PageRoots root
                WHERE root.Kind=node.Kind AND root.PublicId=node.PublicId
                    OR root.Kind=N'Tribe' AND node.Kind=N'Squad' AND root.PublicId=node.ParentPublicId)
            ORDER BY {order};
            """, ct, parameters);
        return new(keys.Select(row => new OverviewKey(ReadString(row, "Kind"), ReadLong(row, "InternalId"), ReadGuid(row, "PublicId"),
            ReadNullableGuid(row, "ParentPublicId") is Guid parent ? $"Tribe:{parent}" : "")).ToArray(), page, total, active);
    }
}
