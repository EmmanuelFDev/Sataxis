using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

/// <summary>Vínculos concretos de las Identidades solicitadas; nunca recorre los consumidores de un catálogo.</summary>
internal static class PersonRelatedOperationSummaryQuery
{
    private sealed record Subject(long PersonId, string EntityType, long EntityId, Guid PublicId, string TypeLabel, string Label)
    {
        public long? OnlyTaskId { get; init; }
        public string? CompactLabel { get; init; }
    }
    private sealed record OwnershipScope(string? OperationVariant, long[]? PersonIds);
    private sealed record PrimaryTransition(Guid SourcePairId, Guid TargetPairId);
    private sealed record PositionContext(string Position, string Unit);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static async Task<IReadOnlyDictionary<long, IReadOnlyList<GovernedOperationSummaryDto>>> LoadAsync(
        SataxisDbContext db, IReadOnlyCollection<long> personIds, CancellationToken ct)
    {
        if (personIds.Count == 0) return new Dictionary<long, IReadOnlyList<GovernedOperationSummaryDto>>();
        var subjects = await LoadSubjectsAsync(db, personIds, ct);
        var ownershipTasks = await LoadOwnershipProposalsAsync(db, personIds, ct);
        if (ownershipTasks.Length > 0)
        {
            var accountIds = ownershipTasks.Select(task => task.EntityId!.Value).Distinct().ToArray();
            var accounts = await db.Accounts.IgnoreQueryFilters().AsNoTracking()
                .Where(account => accountIds.Contains(account.Id))
                .Select(account => new { account.Id, account.PublicId, account.Username,
                    Platform = account.TechnicalPlatform == null ? "" : account.TechnicalPlatform.Name }).ToDictionaryAsync(account => account.Id, ct);
            foreach (var task in ownershipTasks)
            {
                if (!accounts.TryGetValue(task.EntityId!.Value, out var account)) continue;
                foreach (var personId in ReadOwnershipPeople(task.PayloadJson).Intersect(personIds))
                    subjects.Add(new(personId, nameof(Account), account.Id, account.PublicId, "Cuenta",
                        $"Cuenta {account.Username} · {account.Platform}".TrimEnd(' ', '·'))
                    { OnlyTaskId = task.Id, CompactLabel = account.Username });
            }
        }

        var visible = await RelatedOperationSummaryQuery.LoadAsync(db, nameof(Person), subjects.Select(subject =>
            new RelatedOperationSubject(subject.PersonId, subject.EntityType, subject.EntityId, subject.PublicId,
                subject.TypeLabel, subject.Label)
            { OnlyTaskId = subject.OnlyTaskId, CompactLabel = subject.CompactLabel }).ToArray(), ct);
        var reconciliationSubjects = await db.Persons.IgnoreQueryFilters().AsNoTracking()
            .Where(person => personIds.Contains(person.Id))
            .Select(person => new RelatedOperationSubject(person.Id, nameof(Person), person.Id, person.PublicId,
                "Accesos de la Identidad", "Accesos de la Identidad") { CanManageFromContext = true })
            .ToArrayAsync(ct);
        var reconciliations = await RelatedOperationSummaryQuery.LoadAsync(db, nameof(Person), reconciliationSubjects, ct,
            includeOperationalJobs: true, includeFailedOperationalJobs: true,
            operationalJobTypes: [ExecutionQueueTypes.AccessModelPersonReconciliation]);
        visible = personIds.ToDictionary(personId => personId,
            personId => RelatedOperationSummaryQuery.Combine(visible.GetValueOrDefault(personId) ?? [],
                reconciliations.GetValueOrDefault(personId)));
        return await AddPrimaryTransitionLabelsAsync(db, visible, ct);
    }

    private static async Task<IReadOnlyDictionary<long, IReadOnlyList<GovernedOperationSummaryDto>>> AddPrimaryTransitionLabelsAsync(
        SataxisDbContext db,
        IReadOnlyDictionary<long, IReadOnlyList<GovernedOperationSummaryDto>> visible,
        CancellationToken ct)
    {
        var taskIds = visible.Values.SelectMany(operations => operations)
            .Where(operation => operation.EntityType == nameof(PersonOrganizationalAssignment)
                && operation.ActionLabel == "Asignación principal")
            .Select(operation => operation.TaskId).Distinct().ToArray();
        if (taskIds.Length == 0) return visible;

        var snapshots = await (from snapshot in db.AccessChangeEntitySnapshots.IgnoreQueryFilters().AsNoTracking()
            join task in db.ExecutionQueueItems.IgnoreQueryFilters().AsNoTracking()
                on snapshot.ExecutionQueueItemId equals task.Id
            where taskIds.Contains(task.PublicId)
                && snapshot.EntityType == nameof(PersonOrganizationalAssignment)
            select new { task.PublicId, snapshot.BeforeJson, snapshot.AfterJson }).ToArrayAsync(ct);
        var transitions = snapshots.Select(snapshot => new
            {
                snapshot.PublicId,
                Transition = ReadPrimaryTransition(snapshot.BeforeJson, snapshot.AfterJson)
            })
            .Where(item => item.Transition is not null)
            .ToDictionary(item => item.PublicId, item => item.Transition!);
        if (transitions.Count == 0) return visible;

        var pairIds = transitions.Values.SelectMany(transition => new[]
            { transition.SourcePairId, transition.TargetPairId }).Distinct().ToArray();
        var contexts = await (from pair in db.OrganizationUnitPositions.IgnoreQueryFilters().AsNoTracking()
            join position in db.Positions.IgnoreQueryFilters().AsNoTracking() on pair.PositionId equals position.Id
            join unit in db.OrganizationUnits.IgnoreQueryFilters().AsNoTracking() on pair.OrganizationUnitId equals unit.Id
            where pairIds.Contains(pair.PublicId)
            select new { pair.PublicId, Position = position.Name, Unit = unit.Name })
            .ToDictionaryAsync(item => item.PublicId, item => new PositionContext(item.Position, item.Unit), ct);

        return visible.ToDictionary(pair => pair.Key, pair => (IReadOnlyList<GovernedOperationSummaryDto>)pair.Value
            .Select(operation => EnrichPrimaryTransition(operation, transitions, contexts)).ToArray());
    }

    private static PrimaryTransition? ReadPrimaryTransition(string beforeJson, string afterJson)
    {
        try
        {
            var before = JsonSerializer.Deserialize<OrganizationalAssignmentPrimaryDefinition>(
                beforeJson, PersonDefinitionModelCommand.Json);
            var after = JsonSerializer.Deserialize<OrganizationalAssignmentPrimaryDefinition>(
                afterJson, PersonDefinitionModelCommand.Json);
            if (before is null || after is null) return null;
            var effectiveAt = after.Change.EffectiveAt;
            var source = before.Periods.Where(period => period.IsPrimary
                    && period.ValidFrom <= effectiveAt
                    && (!period.ValidTo.HasValue || effectiveAt < period.ValidTo.Value))
                .OrderByDescending(period => period.ValidFrom).FirstOrDefault();
            var target = before.Periods.FirstOrDefault(period => period.Id == before.AssignmentId)
                ?? after.Periods.FirstOrDefault(period => period.Id == after.AssignmentId);
            return source is null || target is null
                ? null
                : new PrimaryTransition(source.OrganizationUnitPositionId, target.OrganizationUnitPositionId);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static GovernedOperationSummaryDto EnrichPrimaryTransition(
        GovernedOperationSummaryDto operation,
        IReadOnlyDictionary<Guid, PrimaryTransition> transitions,
        IReadOnlyDictionary<Guid, PositionContext> contexts)
    {
        if (!transitions.TryGetValue(operation.TaskId, out var transition)
            || !contexts.TryGetValue(transition.SourcePairId, out var source)
            || !contexts.TryGetValue(transition.TargetPairId, out var target)) return operation;
        var compactSource = source.Position == target.Position
            ? $"{source.Position} ({source.Unit})"
            : source.Position;
        var compactTarget = source.Position == target.Position
            ? $"{target.Position} ({target.Unit})"
            : target.Position;
        return operation with
        {
            TransitionLabel = $"{compactSource} → {compactTarget}",
            ElementLabel = $"Cambio de posición: {source.Position} (Unidad {source.Unit}) → {target.Position} (Unidad {target.Unit})"
        };
    }

    private static async Task<List<Subject>> LoadSubjectsAsync(SataxisDbContext db, IReadOnlyCollection<long> people, CancellationToken ct)
    {
        // Incluir filas retiradas, futuras o todavía no efectivas: la tarea decide su visibilidad.
        var subjects = await (from assignment in db.PersonOrganizationalAssignments.IgnoreQueryFilters().AsNoTracking()
            join pair in db.OrganizationUnitPositions.IgnoreQueryFilters().AsNoTracking() on assignment.OrganizationUnitPositionId equals pair.Id
            join position in db.Positions.IgnoreQueryFilters().AsNoTracking() on pair.PositionId equals position.Id
            join unit in db.OrganizationUnits.IgnoreQueryFilters().AsNoTracking() on pair.OrganizationUnitId equals unit.Id
            where people.Contains(assignment.PersonId)
            select new Subject(assignment.PersonId, nameof(PersonOrganizationalAssignment), assignment.Id, assignment.PublicId,
                "Posición",
                "Posición " + position.Name + " (Unidad " + unit.Name + ")")
                { CompactLabel = position.Name }).ToListAsync(ct);
        subjects.AddRange(await (from assignment in db.PersonAdditionalLaborRoleAssignments.IgnoreQueryFilters().AsNoTracking()
            join role in db.LaborRoles.IgnoreQueryFilters().AsNoTracking() on assignment.LaborRoleId equals role.Id
            where people.Contains(assignment.PersonId)
            select new Subject(assignment.PersonId, nameof(PersonAdditionalLaborRoleAssignment), assignment.Id, assignment.PublicId,
                "Rol laboral adicional",
                "Rol laboral adicional " + role.Name) { CompactLabel = role.Name }).ToArrayAsync(ct));
        subjects.AddRange(await db.PersonOrganizationalMovements.IgnoreQueryFilters().AsNoTracking()
            .Where(movement => people.Contains(movement.PersonId))
            .Select(movement => new Subject(movement.PersonId, nameof(PersonOrganizationalMovement), movement.Id, movement.PublicId,
                "Movimiento de Posición", "Movimiento de Posición")).ToArrayAsync(ct));
        subjects.AddRange(await (from assignment in db.PersonAgileRoleAssignments.IgnoreQueryFilters().AsNoTracking()
            join role in db.AgileRoles.IgnoreQueryFilters().AsNoTracking() on assignment.AgileRoleId equals role.Id
            join tribe in db.AgileTribes.IgnoreQueryFilters().AsNoTracking() on assignment.TribeId equals tribe.Id into tribes
            from tribe in tribes.DefaultIfEmpty()
            join squad in db.AgileSquads.IgnoreQueryFilters().AsNoTracking() on assignment.SquadId equals squad.Id into squads
            from squad in squads.DefaultIfEmpty()
            join chapter in db.AgileChapters.IgnoreQueryFilters().AsNoTracking() on assignment.ChapterId equals chapter.Id into chapters
            from chapter in chapters.DefaultIfEmpty()
            join guild in db.AgileGuilds.IgnoreQueryFilters().AsNoTracking() on assignment.GuildId equals guild.Id into guilds
            from guild in guilds.DefaultIfEmpty()
            where people.Contains(assignment.PersonId)
            select new Subject(assignment.PersonId, nameof(PersonAgileRoleAssignment), assignment.Id, assignment.PublicId,
                "Rol Agile",
                "Rol Agile " + role.Name + " · " + assignment.StructureType + " "
                + (assignment.StructureType == "Tribe" ? tribe == null ? assignment.TribeName : tribe.Name
                    : assignment.StructureType == "Squad" ? squad == null ? assignment.SquadName : squad.Name
                    : assignment.StructureType == "Chapter" ? chapter == null ? assignment.ChapterName : chapter.Name
                    : guild == null ? assignment.GuildName : guild.Name)) { CompactLabel = role.Name }).ToArrayAsync(ct));

        var accounts = db.Accounts.IgnoreQueryFilters().AsNoTracking()
            .Where(account => account.PersonId.HasValue && people.Contains(account.PersonId.Value));
        subjects.AddRange(await accounts.Select(account => new Subject(account.PersonId!.Value, nameof(Account), account.Id,
            account.PublicId, "Cuenta", "Cuenta " + account.Username
                + (account.TechnicalPlatform == null ? "" : " · " + account.TechnicalPlatform.Name))
            { CompactLabel = account.Username }).ToArrayAsync(ct));
        subjects.AddRange(await (from link in db.AccountTechnicalConnections.IgnoreQueryFilters().AsNoTracking()
            join account in accounts on link.AccountId equals account.Id
            join connector in db.Connectors.IgnoreQueryFilters().AsNoTracking() on link.ConnectorId equals connector.Id
            join connection in db.TechnicalConnections.IgnoreQueryFilters().AsNoTracking() on link.TechnicalConnectionId equals connection.Id
            select new Subject(account.PersonId!.Value, nameof(AccountTechnicalConnection), link.Id, connection.PublicId,
                "Conector de Cuenta",
                "Cuenta " + account.Username + " · Conector " + connector.Name)
                { CompactLabel = account.Username }).ToArrayAsync(ct));
        // Los cambios de receptores forman parte del comando de modelo de Cuenta/Identidad;
        // esa relación no tiene identidad pública ni un productor gobernado propio.
        return subjects;
    }

    private static async Task<ExecutionQueueItem[]> LoadOwnershipProposalsAsync(SataxisDbContext db,
        IReadOnlyCollection<long> people, CancellationToken ct)
    {
        // El destino todavía no posee la Cuenta. Usar los extremos congelados del productor,
        // sin buscar coincidencias textuales de nombres ni cargar propuestas de otras familias.
        if (db.Database.IsSqlServer())
        {
            var emptyJson = "{}";
            return await db.ExecutionQueueItems.FromSqlInterpolated($"""
                SELECT q.* FROM [sataxis].[ExecutionQueueItem] q WITH (READCOMMITTED, FORCESEEK, INDEX(IX_ExecutionQueueItem_EntityIdentity))
                WHERE q.EntityType={nameof(Account)} AND q.JobType={ExecutionQueueTypes.AccessModelReconciliation}
                  AND q.OperationType={ExecutionOperationTypes.UpdateAttributes} AND q.IsDeleted=0 AND q.EntityId IS NOT NULL
                  AND JSON_VALUE(CASE WHEN ISJSON(q.PayloadJson)=1 THEN q.PayloadJson ELSE {emptyJson} END, '$.operationVariant')={AccountIdentityApplicationService.OperationVariant}
                  AND EXISTS (SELECT 1 FROM OPENJSON(CASE WHEN ISJSON(q.PayloadJson)=1 THEN q.PayloadJson ELSE {emptyJson} END, '$.personIds') p
                    INNER JOIN OPENJSON({JsonSerializer.Serialize(people)}) WITH (Id bigint '$') requested ON requested.Id=TRY_CONVERT(bigint,p.value)
                    WHERE p.type=2)
                """).IgnoreQueryFilters().AsNoTracking().ToArrayAsync(ct);
        }
        var candidates = await ExecutionQueueDependencyQuery.ReadCommitted(db).IgnoreQueryFilters().AsNoTracking()
            .Where(task => !task.IsDeleted && task.EntityId.HasValue && task.EntityType == nameof(Account) && task.JobType == ExecutionQueueTypes.AccessModelReconciliation
                && task.OperationType == ExecutionOperationTypes.UpdateAttributes).ToArrayAsync(ct);
        return candidates.Where(task => ReadOwnershipPeople(task.PayloadJson).Intersect(people).Any()).ToArray();
    }

    private static long[] ReadOwnershipPeople(string payload)
    {
        try
        {
            var scope = JsonSerializer.Deserialize<OwnershipScope>(payload, Json);
            return scope?.OperationVariant == AccountIdentityApplicationService.OperationVariant ? scope.PersonIds ?? [] : [];
        }
        catch (JsonException) { return []; }
    }
}
