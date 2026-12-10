using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Data;

/// <summary>Vigencia de una asignación Agile en consultas de población con un instante compartido.</summary>
internal static class AgileEffectiveAssignmentQuery
{
    private static readonly string[] ContextStatuses = ["", "Activo", "Active", "Pendiente de baja", "Baja fallida"];

    internal const string ConfigurationStructureNameSql = "CASE cr.StructureType WHEN N'Tribe' THEN (SELECT Name FROM sataxis.AgileTribe WHERE Id=cr.StructureId) WHEN N'Squad' THEN (SELECT Name FROM sataxis.AgileSquad WHERE Id=cr.StructureId) WHEN N'Chapter' THEN (SELECT Name FROM sataxis.AgileChapter WHERE Id=cr.StructureId) WHEN N'Guild' THEN (SELECT Name FROM sataxis.AgileGuild WHERE Id=cr.StructureId) ELSE N'' END";
    internal const string ConfigurationDisplayStatusSql = "CASE WHEN cr.Status=N'Pendiente' OR task.Status IN(N'Paused',N'Scheduled',N'Queued',N'Retry',N'Running') THEN COALESCE(NULLIF(JSON_VALUE(snapshot.AfterJson,N'$.Status'),N''),cr.Status) ELSE cr.Status END";

    internal const string ContextJoin = @"
JOIN sataxis.AgileRole agileRole ON agileRole.Id=a.AgileRoleId
JOIN sataxis.AgileStructureRoleConfiguration acr ON acr.AgileRoleId=a.AgileRoleId
  AND acr.StructureType=a.StructureType
  AND ((acr.StructureType=N'Tribe' AND acr.StructureId=a.TribeId)
    OR (acr.StructureType=N'Squad' AND acr.StructureId=a.SquadId)
    OR (acr.StructureType=N'Chapter' AND acr.StructureId=a.ChapterId)
    OR (acr.StructureType=N'Guild' AND acr.StructureId=a.GuildId))";

    internal const string CurrentPredicate = @"
  AND a.Status IN (N'Activo',N'Active',N'Temporal',N'Pendiente de baja',N'Baja fallida')
  AND (a.StartDate IS NULL OR a.StartDate<=@effectiveAt)
  AND (a.EndDate IS NULL OR a.EndDate>@effectiveAt)
  AND acr.IsDeleted=0 AND acr.Status IN (N'',N'Activo',N'Active',N'Pendiente de baja',N'Baja fallida')
  AND (acr.ValidFrom IS NULL OR acr.ValidFrom<=@effectiveAt)
  AND (acr.ValidTo IS NULL OR acr.ValidTo>@effectiveAt)
  AND agileRole.IsDeleted=0
  AND agileRole.Status IN (N'',N'Activo',N'Active',N'Pendiente de baja',N'Baja fallida')
  AND (agileRole.ValidFrom IS NULL OR agileRole.ValidFrom<=@effectiveAt)
  AND (agileRole.ValidTo IS NULL OR agileRole.ValidTo>@effectiveAt)
  AND (
    (a.StructureType=N'Tribe' AND EXISTS (
      SELECT 1 FROM sataxis.AgileTribe t
      WHERE t.Id=a.TribeId AND t.IsDeleted=0
        AND t.Status IN (N'',N'Activo',N'Active',N'Pendiente de baja',N'Baja fallida')
        AND (t.StartDate IS NULL OR t.StartDate<=@effectiveAt)
        AND (t.EndDate IS NULL OR t.EndDate>@effectiveAt)))
    OR (a.StructureType=N'Squad' AND EXISTS (
      SELECT 1 FROM sataxis.AgileSquad s
      JOIN sataxis.AgileTribe t ON t.Id=s.TribeId AND t.IsDeleted=0
      WHERE s.Id=a.SquadId AND s.IsDeleted=0
        AND s.Status IN (N'',N'Activo',N'Active',N'Pendiente de baja',N'Baja fallida')
        AND t.Status IN (N'',N'Activo',N'Active',N'Pendiente de baja',N'Baja fallida')
        AND (s.StartDate IS NULL OR s.StartDate<=@effectiveAt)
        AND (s.EndDate IS NULL OR s.EndDate>@effectiveAt)
        AND (t.StartDate IS NULL OR t.StartDate<=@effectiveAt)
        AND (t.EndDate IS NULL OR t.EndDate>@effectiveAt)))
    OR (a.StructureType=N'Chapter' AND EXISTS (
      SELECT 1 FROM sataxis.AgileChapter c
      WHERE c.Id=a.ChapterId AND c.IsDeleted=0
        AND c.Status IN (N'',N'Activo',N'Active',N'Pendiente de baja',N'Baja fallida')))
    OR (a.StructureType=N'Guild' AND EXISTS (
      SELECT 1 FROM sataxis.AgileGuild g
      WHERE g.Id=a.GuildId AND g.IsDeleted=0
        AND g.Status IN (N'',N'Activo',N'Active',N'Pendiente de baja',N'Baja fallida')))
  )";

    internal const string MembershipCte = @"WITH EffectiveAgileMembership AS (
SELECT a.Id AssignmentId, a.PersonId, a.AgileRoleId, acr.Id ConfigurationId,
    COALESCE(a.TribeId, membershipSquad.TribeId) TribeId, a.SquadId, a.ChapterId, a.GuildId
FROM sataxis.PersonAgileRoleAssignment a
" + ContextJoin + @"
LEFT JOIN sataxis.AgileSquad membershipSquad ON membershipSquad.Id=a.SquadId AND membershipSquad.IsDeleted=0
WHERE a.IsDeleted=0
" + CurrentPredicate + "\n)\n";

    internal static string WithMemberCounts(string dimension)
    {
        if (dimension is not ("TribeId" or "SquadId" or "ChapterId" or "GuildId" or "AgileRoleId" or "ConfigurationId"))
            throw new ArgumentException("La dimensión de membresía Agile no es válida.", nameof(dimension));
        // Una agrupación para el conjunto conserva COUNT DISTINCT sin recalcular
        // toda la vigencia de las asignaciones por cada fila de la página.
        return MembershipCte + $"""
            , EffectiveAgileMemberCounts AS (
                SELECT {dimension} EntityId,COUNT(DISTINCT PersonId) MemberCount
                FROM EffectiveAgileMembership WHERE {dimension} IS NOT NULL
                GROUP BY {dimension}
            )

            """;
    }

    internal static IQueryable<PersonAgileRoleAssignment> At(SataxisDbContext db, DateTimeOffset effectiveAt)
    {
        var roles = db.AgileRoles.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && ContextStatuses.Contains(x.Status)
                && (!x.ValidFrom.HasValue || x.ValidFrom <= effectiveAt) && (!x.ValidTo.HasValue || x.ValidTo > effectiveAt));
        var configurations = db.AgileStructureRoleConfigurations.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && ContextStatuses.Contains(x.Status)
                && (!x.ValidFrom.HasValue || x.ValidFrom <= effectiveAt) && (!x.ValidTo.HasValue || x.ValidTo > effectiveAt));
        var tribes = TribesAt(db, effectiveAt);
        var squads = db.AgileSquads.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && ContextStatuses.Contains(x.Status)
                && (!x.StartDate.HasValue || x.StartDate <= effectiveAt) && (!x.EndDate.HasValue || x.EndDate > effectiveAt)
                && tribes.Any(tribe => tribe.Id == x.TribeId));
        var chapters = db.AgileChapters.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && ContextStatuses.Contains(x.Status));
        var guilds = db.AgileGuilds.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && ContextStatuses.Contains(x.Status));
        return DeclaredAt(db.PersonAgileRoleAssignments.AsNoTracking().IgnoreQueryFilters(), effectiveAt)
            .Where(x => roles.Any(role => role.Id == x.AgileRoleId)
                && configurations.Any(c => c.AgileRoleId == x.AgileRoleId && c.StructureType == x.StructureType
                    && c.TribeId == x.TribeId && c.SquadId == x.SquadId && c.ChapterId == x.ChapterId && c.GuildId == x.GuildId)
                && (x.StructureType == "Tribe" && tribes.Any(t => t.Id == x.TribeId)
                    || x.StructureType == "Squad" && squads.Any(s => s.Id == x.SquadId)
                    || x.StructureType == "Chapter" && chapters.Any(c => c.Id == x.ChapterId)
                    || x.StructureType == "Guild" && guilds.Any(g => g.Id == x.GuildId)));
    }

    internal static IQueryable<AgileTribe> TribesAt(SataxisDbContext db, DateTimeOffset effectiveAt)
        => db.AgileTribes.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && ContextStatuses.Contains(x.Status)
                && (!x.StartDate.HasValue || x.StartDate <= effectiveAt) && (!x.EndDate.HasValue || x.EndDate > effectiveAt));

    internal static IQueryable<PersonAgileRoleAssignment> DeclaredAt(
        IQueryable<PersonAgileRoleAssignment> assignments, DateTimeOffset effectiveAt)
        => assignments.Where(x => !x.IsDeleted
            && (x.Status == "Active" || x.Status == "Activo" || x.Status == "Temporal"
                || x.Status == "Pendiente de baja" || x.Status == "Baja fallida")
            && (!x.StartDate.HasValue || x.StartDate <= effectiveAt)
            && (!x.EndDate.HasValue || x.EndDate > effectiveAt));
}
