using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using SATAxis.Application.Agile;
using SATAxis.Application.Common;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Infrastructure.Persistence;

/// <summary>
/// Frontera común de integridad para funciones actuales y propuestas Agile.
/// Los locks son transaccionales y se comparten entre API y Worker.
/// </summary>
internal static class PersonFunctionPolicyPersistence
{
    private const string Gate = "SATAxis:PersonFunctions:Policy";
    private static readonly string[] StructureTypes = ["AgileTribe", "AgileSquad", "AgileChapter", "AgileGuild"];
    private static readonly IReadOnlyDictionary<Type, string[]> PersonFields = new Dictionary<Type, string[]>
    {
        [typeof(AgileTribe)] = [nameof(AgileTribe.TribeOwnerPersonId)],
        [typeof(AgileSquad)] = [nameof(AgileSquad.ProductOwnerPersonId), nameof(AgileSquad.TechnicalLeadPersonId), nameof(AgileSquad.FunctionalOwnerPersonId)],
        [typeof(AgileChapter)] = [nameof(AgileChapter.ChapterLeadPersonId)],
        [typeof(AgileGuild)] = [nameof(AgileGuild.CommunityLeadPersonId)],
        [typeof(OrganizationUnit)] = [nameof(OrganizationUnit.ResponsiblePersonId)],
        [typeof(TechnicalPlatform)] = [nameof(TechnicalPlatform.TechnicalOwnerPersonId), nameof(TechnicalPlatform.FunctionalOwnerPersonId), nameof(TechnicalPlatform.SecurityOwnerPersonId)],
        [typeof(BusinessApplication)] = [nameof(BusinessApplication.FunctionalOwnerPersonId), nameof(BusinessApplication.TechnicalOwnerPersonId)],
        [typeof(PersonAgileRoleAssignment)] = [nameof(PersonAgileRoleAssignment.PersonId)]
    };

    public static bool HasRelevantChanges(SataxisDbContext db) => db.ChangeTracker.Entries().Any(IsRelevant);

    private static bool IsRelevant(EntityEntry entry)
    {
        if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted)) return false;
        if (entry.Entity is SystemParameter parameter)
            return parameter.Key.Equals(PersonFunctionPolicyParameters.AllowMultiple, StringComparison.OrdinalIgnoreCase)
                || string.Equals(entry.OriginalValues.GetValue<string>(nameof(SystemParameter.Key)),
                    PersonFunctionPolicyParameters.AllowMultiple, StringComparison.OrdinalIgnoreCase);
        if (entry.Entity is AccessChangeEntitySnapshot snapshot) return StructureTypes.Contains(snapshot.EntityType);
        if (!PersonFields.TryGetValue(entry.Entity.GetType(), out var fields)) return false;
        return entry.State != EntityState.Modified || entry.Properties.Any(property => property.IsModified
            && (fields.Contains(property.Metadata.Name) || property.Metadata.Name is "Status" or "IsDeleted"
                or "StartDate" or "EndDate" or "TribeId" or "SquadId" or "ChapterId" or "GuildId"
                or "ParentOrganizationUnitId" or "AgileRoleId" or "RemovalCompletedAt"));
    }

    public static Task AcquireHierarchyAsync(SataxisDbContext db, CancellationToken ct) =>
        LockAsync(db, Gate, "Exclusive", ct);

    public static async Task ValidateChangesAsync(SataxisDbContext db, CancellationToken ct)
    {
        var entries = db.ChangeTracker.Entries().Where(IsRelevant).ToArray();
        if (entries.Length == 0) return;
        var allPeople = entries.Any(entry => entry.Entity is SystemParameter or AccessChangeEntitySnapshot
            || entry.Entity is OrganizationUnit && Changed(entry, nameof(OrganizationUnit.ParentOrganizationUnitId))
            || entry.Entity is AgileSquad && Changed(entry, nameof(AgileSquad.TribeId)));
        await LockAsync(db, Gate, allPeople ? "Exclusive" : "Shared", ct).ConfigureAwait(false);
        HashSet<long>? people = allPeople ? null : [];
        if (people is not null)
        {
            foreach (var entry in entries)
            {
                if (!PersonFields.TryGetValue(entry.Entity.GetType(), out var fields)) continue;
                foreach (var field in fields)
                {
                    AddId(people, entry.Property(field).CurrentValue);
                    AddId(people, entry.Property(field).OriginalValue);
                }
            }
            foreach (var personId in people.Order())
                await LockAsync(db, $"SATAxis:PersonFunctions:Person:{personId}", "Exclusive", ct).ConfigureAwait(false);
        }
        var conflicts = await FindConflictsAsync(db, people, null, ct).ConfigureAwait(false);
        if (conflicts.Count > 0) throw new PersonFunctionConflictException(await DescribeAsync(db, conflicts[0], ct).ConfigureAwait(false));
    }

    public static async Task ValidatePersonAsync(SataxisDbContext db, long personId, CancellationToken ct)
    {
        await AcquirePersonAsync(db, personId, ct).ConfigureAwait(false);
        var conflicts = await FindConflictsAsync(db, [personId], null, ct).ConfigureAwait(false);
        if (conflicts.Count > 0) throw new PersonFunctionConflictException(await DescribeAsync(db, conflicts[0], ct).ConfigureAwait(false));
    }

    public static async Task AcquirePersonAsync(SataxisDbContext db, long personId, CancellationToken ct)
    {
        await LockAsync(db, Gate, "Shared", ct).ConfigureAwait(false);
        await LockAsync(db, $"SATAxis:PersonFunctions:Person:{personId}", "Exclusive", ct).ConfigureAwait(false);
    }

    public static async Task<bool> ReadAllowMultipleAsync(SataxisDbContext db, CancellationToken ct)
    {
        var tracked = db.ChangeTracker.Entries<SystemParameter>().FirstOrDefault(entry =>
            entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted
            && (entry.Entity.Key.Equals(PersonFunctionPolicyParameters.AllowMultiple, StringComparison.OrdinalIgnoreCase)
                || string.Equals(entry.OriginalValues.GetValue<string>(nameof(SystemParameter.Key)), PersonFunctionPolicyParameters.AllowMultiple, StringComparison.OrdinalIgnoreCase)));
        string? value;
        if (tracked is not null)
            value = tracked.State == EntityState.Deleted || tracked.Entity.IsDeleted
                || !tracked.Entity.Key.Equals(PersonFunctionPolicyParameters.AllowMultiple, StringComparison.OrdinalIgnoreCase)
                ? null : tracked.Entity.Value;
        else
            value = await db.SystemParameters.AsNoTracking()
                .Where(x => x.Key == PersonFunctionPolicyParameters.AllowMultiple)
                .Select(x => x.Value).SingleOrDefaultAsync(ct).ConfigureAwait(false);
        if (value is null) return PersonFunctionPolicyParameters.DefaultAllowMultiple;
        if (bool.TryParse(value, out var allowed)) return allowed;
        throw new InvalidOperationException("La política de funciones simultáneas no contiene un valor booleano válido.");
    }

    public static async Task<IReadOnlyList<PersonFunctionConflict>> FindConflictsAsync(
        SataxisDbContext db, HashSet<long>? people, bool? allowMultiple, CancellationToken ct, PersonFunctionDraft? draft = null)
    {
        var detectChanges = db.ChangeTracker.AutoDetectChangesEnabled;
        if (detectChanges) db.ChangeTracker.DetectChanges();
        db.ChangeTracker.AutoDetectChangesEnabled = false;
        try
        {
            return await FindConflictsCoreAsync(db, people, allowMultiple, ct, draft).ConfigureAwait(false);
        }
        finally
        {
            db.ChangeTracker.AutoDetectChangesEnabled = detectChanges;
        }
    }

    private static async Task<IReadOnlyList<PersonFunctionConflict>> FindConflictsCoreAsync(
        SataxisDbContext db, HashSet<long>? people, bool? allowMultiple, CancellationToken ct, PersonFunctionDraft? draft)
    {
        var allowed = allowMultiple ?? await ReadAllowMultipleAsync(db, ct).ConfigureAwait(false);
        var rows = new List<PersonFunctionOccupancy>();
        var parents = new Dictionary<PersonFunctionScope, HashSet<PersonFunctionScope>>();
        // Materializar una vez: Entries() vuelve a detectar cambios en todo el contexto.
        // Repetirlo por cada autoridad vuelve muy costosas las cargas de escenarios grandes.
        var trackedIds = new Dictionary<BaseEntity, long>(ReferenceEqualityComparer.Instance);
        foreach (var entry in db.ChangeTracker.Entries<BaseEntity>())
            trackedIds[entry.Entity] = (long)entry.Property("Id").CurrentValue!;
        long EntityId(BaseEntity entity) => trackedIds.GetValueOrDefault(entity, entity.Id);

        void Parent(PersonFunctionScope child, PersonFunctionScope parent)
        {
            if (!parents.TryGetValue(child, out var direct)) parents[child] = direct = [];
            direct.Add(parent);
        }
        void Owner(long? person, string type, long id, string name, string field, string label,
            DateTimeOffset? from = null, DateTimeOffset? to = null, string version = "actual")
        {
            if (!person.HasValue || people is not null && !people.Contains(person.Value)) return;
            rows.Add(new(person.Value, new(type, id), name, field, label, $"{type}:{id}:{field}", from, to, version));
        }

        var tribes = await LoadAsync(db, db.AgileTribes, ct).ConfigureAwait(false);
        var squads = await LoadAsync(db, db.AgileSquads, ct).ConfigureAwait(false);
        foreach (var entity in tribes)
        {
            if (!Available(entity.Status) || entity.IsDeleted) continue;
            Owner(entity.TribeOwnerPersonId, "AgileTribe", EntityId(entity), entity.Name, "TribeOwner", "Responsable de Tribu", entity.StartDate, entity.EndDate);
        }
        foreach (var entity in squads)
        {
            if (entity.IsDeleted) continue;
            var id = EntityId(entity);
            Parent(new("AgileSquad", id), new("AgileTribe", entity.TribeId));
            if (!Available(entity.Status)) continue;
            Owner(entity.ProductOwnerPersonId, "AgileSquad", id, entity.Name, "ProductOwner", "Responsable de Producto", entity.StartDate, entity.EndDate);
            Owner(entity.TechnicalLeadPersonId, "AgileSquad", id, entity.Name, "TechnicalLead", "Líder Técnico", entity.StartDate, entity.EndDate);
            Owner(entity.FunctionalOwnerPersonId, "AgileSquad", id, entity.Name, "FunctionalOwner", "Responsable Funcional", entity.StartDate, entity.EndDate);
        }
        var chapters = await LoadAsync(db, db.AgileChapters, ct).ConfigureAwait(false);
        var guilds = await LoadAsync(db, db.AgileGuilds, ct).ConfigureAwait(false);
        foreach (var entity in chapters)
            if (!entity.IsDeleted && Available(entity.Status))
                Owner(entity.ChapterLeadPersonId, "AgileChapter", EntityId(entity), entity.Name, "ChapterLead", "Responsable de Chapter");
        foreach (var entity in guilds)
            if (!entity.IsDeleted && Available(entity.Status))
                Owner(entity.CommunityLeadPersonId, "AgileGuild", EntityId(entity), entity.Name, "CommunityLead", "Responsable de Guild");
        foreach (var entity in await LoadAsync(db, db.OrganizationUnits, ct).ConfigureAwait(false))
        {
            if (entity.IsDeleted) continue;
            var id = EntityId(entity);
            if (entity.ParentOrganizationUnitId.HasValue)
                Parent(new("OrganizationUnit", id), new("OrganizationUnit", entity.ParentOrganizationUnitId.Value));
            if (Available(entity.Status))
                Owner(entity.ResponsiblePersonId, "OrganizationUnit", id, entity.Name, "Responsible", "Responsable de Unidad Organizativa");
        }
        foreach (var entity in await LoadAsync(db, db.TechnicalPlatforms, ct).ConfigureAwait(false))
        {
            if (entity.IsDeleted || !Available(entity.Status)) continue;
            var id = EntityId(entity);
            Owner(entity.TechnicalOwnerPersonId, "TechnicalPlatform", id, entity.Name, "TechnicalOwner", "Responsable Técnico");
            Owner(entity.FunctionalOwnerPersonId, "TechnicalPlatform", id, entity.Name, "FunctionalOwner", "Responsable Funcional");
            Owner(entity.SecurityOwnerPersonId, "TechnicalPlatform", id, entity.Name, "SecurityOwner", "Responsable de Seguridad");
        }
        foreach (var entity in await LoadAsync(db, db.BusinessApplications, ct).ConfigureAwait(false))
        {
            if (entity.IsDeleted || !Available(entity.Status)) continue;
            var id = EntityId(entity);
            Owner(entity.TechnicalOwnerPersonId, "BusinessApplication", id, entity.Name, "TechnicalOwner", "Responsable Técnico");
            Owner(entity.FunctionalOwnerPersonId, "BusinessApplication", id, entity.Name, "FunctionalOwner", "Responsable Funcional");
        }

        var assignmentsQuery = db.PersonAgileRoleAssignments.AsQueryable();
        if (people is not null) assignmentsQuery = assignmentsQuery.Where(x => people.Contains(x.PersonId));
        var assignmentFunctions = new Dictionary<long, PersonFunctionOccupancy>();
        foreach (var assignment in await LoadAsync(db, assignmentsQuery, ct).ConfigureAwait(false))
        {
            if (people is not null && !people.Contains(assignment.PersonId)) continue;
            if (assignment.IsDeleted || assignment.RemovalCompletedAt.HasValue || Terminal(assignment.Status)) continue;
            var structureId = assignment.TribeId ?? assignment.SquadId ?? assignment.ChapterId ?? assignment.GuildId;
            if (!structureId.HasValue) continue;
            var name = assignment.TribeName ?? assignment.SquadName ?? assignment.ChapterName ?? assignment.GuildName ?? assignment.StructureType;
            var function = new PersonFunctionOccupancy(assignment.PersonId, new("Agile" + assignment.StructureType, structureId.Value), name,
                $"AgileRole:{assignment.AgileRoleId}", assignment.AgileRoleName ?? "Rol Agile",
                $"PersonAgileRoleAssignment:{EntityId(assignment)}", assignment.StartDate, assignment.EndDate);
            rows.Add(function);
            if (EntityId(assignment) > 0) assignmentFunctions[EntityId(assignment)] = function;
        }
        // Una edición pendiente reserva también las fechas que propone. Ambas versiones
        // conservan la misma relación, así que la política no las enfrenta entre sí.
        if (assignmentFunctions.Count > 0)
        {
            var assignmentIds = assignmentFunctions.Keys.ToArray();
            var edits = await (from snapshot in db.AccessChangeEntitySnapshots.AsNoTracking()
                join queue in ExecutionQueueDependencyQuery.ReadCommitted(db).BlockingModelOperations().AsNoTracking()
                    on snapshot.ExecutionQueueItemId equals queue.Id
                where snapshot.EntityType == nameof(PersonAgileRoleAssignment) && !snapshot.IsDeleted
                    && assignmentIds.Contains(snapshot.EntityId)
                    && snapshot.AppliedAt == null && snapshot.RevertedAt == null
                    && queue.JobType == ExecutionQueueTypes.FormalOrganizationLifecycle
                    && queue.EntityType == snapshot.EntityType && queue.EntityId == snapshot.EntityId && !queue.IsDeleted
                    && queue.Status != ExecutionQueueStatuses.Completed && queue.Status != ExecutionQueueStatuses.Cancelled
                    && queue.Status != ExecutionQueueStatuses.Rejected
                select new { snapshot.EntityId, snapshot.AfterJson, queue.PayloadJson }).ToArrayAsync(ct).ConfigureAwait(false);
            foreach (var edit in edits)
            {
                if (!assignmentFunctions.TryGetValue(edit.EntityId, out var function)) continue;
                using var payload = JsonDocument.Parse(edit.PayloadJson);
                if (!payload.RootElement.TryGetProperty("operationVariant", out var variant)
                    || variant.GetString() != AgileAssignmentPlanOperations.EditValidity) continue;
                using var proposal = JsonDocument.Parse(edit.AfterJson);
                rows.Add(function with { StartDate = Date(proposal.RootElement, "ValidFrom"), EndDate = Date(proposal.RootElement, "ValidTo") });
            }
        }

        // Las estructuras también reservan las funciones de sus propuestas todavía no aplicadas.
        var snapshots = await db.AccessChangeEntitySnapshots.AsNoTracking()
            .Where(x => !x.IsDeleted && StructureTypes.Contains(x.EntityType)
                && !x.AppliedAt.HasValue && !x.RevertedAt.HasValue
                && ExecutionQueueDependencyQuery.ReadCommitted(db).Any(q => q.Id == x.ExecutionQueueItemId
                    && !q.IsDeleted && q.Status != "Completed" && q.Status != "Cancelled"))
            .ToListAsync(ct).ConfigureAwait(false);
        foreach (var entry in db.ChangeTracker.Entries<AccessChangeEntitySnapshot>())
        {
            if (!StructureTypes.Contains(entry.Entity.EntityType) || entry.State == EntityState.Unchanged) continue;
            snapshots.RemoveAll(x => x.Id == entry.Entity.Id);
            if (entry.State != EntityState.Deleted && !entry.Entity.IsDeleted && !entry.Entity.AppliedAt.HasValue
                && !entry.Entity.RevertedAt.HasValue) snapshots.Add(entry.Entity);
        }
        foreach (var snapshot in snapshots)
        {
            using var json = JsonDocument.Parse(snapshot.AfterJson);
            var value = json.RootElement;
            if (value.ValueKind != JsonValueKind.Object)
                throw new InvalidOperationException("La propuesta de funciones de la estructura no es válida.");
            if (!value.EnumerateObject().Any() || Boolean(value, "IsDeleted") || !Available(String(value, "Status"))) continue;
            var type = snapshot.EntityType;
            var id = snapshot.EntityId;
            var name = String(value, "Name");
            var from = Date(value, "ValidFrom");
            var to = Date(value, "ValidTo");
            var version = $"propuesta:{snapshot.ExecutionQueueItemId}";
            if (type == "AgileSquad")
            {
                var tribeId = Long(value, "TribeId");
                if (tribeId.HasValue) Parent(new(type, id), new("AgileTribe", tribeId.Value));
                Owner(Long(value, "ProductOwnerPersonId"), type, id, name, "ProductOwner", "Responsable de Producto", from, to, version);
                Owner(Long(value, "TechnicalLeadPersonId"), type, id, name, "TechnicalLead", "Líder Técnico", from, to, version);
                Owner(Long(value, "FunctionalOwnerPersonId"), type, id, name, "FunctionalOwner", "Responsable Funcional", from, to, version);
            }
            else
            {
                var field = type switch { "AgileTribe" => "TribeOwner", "AgileChapter" => "ChapterLead", _ => "CommunityLead" };
                Owner(Long(value, "OwnerPersonId"), type, id, name, field, "Responsable", from, to, version);
            }
        }
        var localPeriods = new Dictionary<PersonFunctionScope, (DateTimeOffset? Start, DateTimeOffset? End)>();
        foreach (var row in tribes.Where(x => !x.IsDeleted && Available(x.Status)))
            localPeriods[new(nameof(AgileTribe), EntityId(row))] = (row.StartDate, row.EndDate);
        foreach (var row in squads.Where(x => !x.IsDeleted && Available(x.Status)))
            localPeriods[new(nameof(AgileSquad), EntityId(row))] = (row.StartDate, row.EndDate);
        foreach (var row in chapters.Where(x => !x.IsDeleted && Available(x.Status)))
            localPeriods[new(nameof(AgileChapter), EntityId(row))] = (null, null);
        foreach (var row in guilds.Where(x => !x.IsDeleted && Available(x.Status)))
            localPeriods[new(nameof(AgileGuild), EntityId(row))] = (null, null);
        var localOwners = await db.ModelChangeRequests.AsNoTracking().Where(row => !row.IsDeleted && row.ExecutionQueueItemId == null
                && StructureTypes.Contains(row.EntityType)
                && row.OperationType == ExecutionOperationTypes.UpdateAttributes
                && (row.Status == ModelChangeRequestStatuses.PendingApproval || row.Status == ModelChangeRequestStatuses.Accepted
                    || row.Status == ModelChangeRequestStatuses.Failed))
            .Select(row => new { row.PublicId, row.EntityType, row.EntityId, row.Snapshot.AfterJson }).ToArrayAsync(ct).ConfigureAwait(false);
        var proposedOwners = new List<(Guid RequestId, Guid PersonId, PersonFunctionScope Scope, string Name, string Field, string Label)>();
        foreach (var proposal in localOwners)
        {
            var scope = new PersonFunctionScope(proposal.EntityType, proposal.EntityId);
            if (!localPeriods.ContainsKey(scope)) continue;
            using var snapshot = JsonDocument.Parse(proposal.AfterJson);
            var value = snapshot.RootElement;
            var name = String(value, "name");
            switch (proposal.EntityType)
            {
                case nameof(AgileTribe): AddOwner("ownerPersonId", "TribeOwner", "Responsable de Tribu"); break;
                case nameof(AgileChapter): AddOwner("ownerPersonId", "ChapterLead", "Responsable"); break;
                case nameof(AgileGuild): AddOwner("ownerPersonId", "CommunityLead", "Responsable"); break;
                case nameof(AgileSquad):
                    AddOwner("productOwnerPersonId", "ProductOwner", "Responsable de Producto");
                    AddOwner("technicalLeadPersonId", "TechnicalLead", "Líder Técnico");
                    AddOwner("functionalOwnerPersonId", "FunctionalOwner", "Responsable Funcional");
                    break;
            }

            void AddOwner(string property, string field, string label)
            {
                if (Guid.TryParse(String(value, property), out var personId))
                    proposedOwners.Add((proposal.PublicId, personId, scope, name, field, label));
            }
        }
        if (proposedOwners.Count > 0)
        {
            var ids = proposedOwners.Select(x => x.PersonId).Distinct().ToArray();
            var ownerIds = await db.Persons.AsNoTracking().Where(x => ids.Contains(x.PublicId))
                .ToDictionaryAsync(x => x.PublicId, x => x.Id, ct).ConfigureAwait(false);
            foreach (var proposal in proposedOwners)
            {
                if (!ownerIds.TryGetValue(proposal.PersonId, out var personId)) continue;
                var period = localPeriods[proposal.Scope];
                Owner(personId, proposal.Scope.EntityType, proposal.Scope.EntityId, proposal.Name, proposal.Field, proposal.Label,
                    period.Start, period.End, $"propuesta:{proposal.RequestId}");
            }
        }
        if (draft is not null)
        {
            rows.RemoveAll(x => x.Scope == draft.Scope && x.AuthorityVersion == "actual");
            rows.AddRange(draft.Functions);
            if (draft.ReplaceParent)
            {
                parents.Remove(draft.Scope);
                if (draft.Parent is not null) Parent(draft.Scope, draft.Parent);
            }
        }
        return PersonFunctionPolicy.Evaluate(rows, parents, allowed, DateTimeOffset.UtcNow);
    }

    public static async Task<string> DescribeAsync(SataxisDbContext db, PersonFunctionConflict conflict, CancellationToken ct)
    {
        var name = await db.Persons.AsNoTracking().Where(x => x.Id == conflict.First.PersonId)
            .Select(x => x.FirstName + " " + x.LastName).FirstOrDefaultAsync(ct).ConfigureAwait(false) ?? "La Identidad seleccionada";
        if (string.IsNullOrWhiteSpace(name)) name = "La Identidad seleccionada";
        var first = await DescribeFunctionAsync(db, conflict.First, ct).ConfigureAwait(false);
        var second = await DescribeFunctionAsync(db, conflict.Second, ct).ConfigureAwait(false);
        var detail = $"{name.Trim()}: {first} y {second}.";
        return conflict.IsDuplicate
            ? $"La misma asignación de Rol Agile tiene vigencias superpuestas. {detail}"
            : $"La política global no permite funciones simultáneas en la misma estructura o en sus niveles jerárquicos relacionados. {detail}";
    }

    private static async Task<string> DescribeFunctionAsync(SataxisDbContext db, PersonFunctionOccupancy function, CancellationToken ct)
    {
        var entityName = function.EntityName;
        if (string.IsNullOrWhiteSpace(entityName) || function.AuthorityVersion is null)
        {
            var names = function.Scope.EntityType switch
            {
                "AgileTribe" => db.AgileTribes.Where(x => x.Id == function.Scope.EntityId).Select(x => x.Name),
                "AgileSquad" => db.AgileSquads.Where(x => x.Id == function.Scope.EntityId).Select(x => x.Name),
                "AgileChapter" => db.AgileChapters.Where(x => x.Id == function.Scope.EntityId).Select(x => x.Name),
                "AgileGuild" => db.AgileGuilds.Where(x => x.Id == function.Scope.EntityId).Select(x => x.Name),
                "OrganizationUnit" => db.OrganizationUnits.Where(x => x.Id == function.Scope.EntityId).Select(x => x.Name),
                "TechnicalPlatform" => db.TechnicalPlatforms.Where(x => x.Id == function.Scope.EntityId).Select(x => x.Name),
                _ => db.BusinessApplications.Where(x => x.Id == function.Scope.EntityId).Select(x => x.Name)
            };
            entityName = await names.FirstOrDefaultAsync(ct).ConfigureAwait(false) ?? "entidad seleccionada";
        }
        var functionName = function.FunctionName;
        if (function.FunctionKey.StartsWith("AgileRole:", StringComparison.Ordinal)
            && long.TryParse(function.FunctionKey[10..], out var roleId))
            functionName = await db.AgileRoles.Where(x => x.Id == roleId).Select(x => x.Name).FirstOrDefaultAsync(ct).ConfigureAwait(false);
        var period = function.StartDate.HasValue || function.EndDate.HasValue
            ? $" (vigencia {function.StartDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "sin inicio"} a {function.EndDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "sin fin"})" : string.Empty;
        var task = string.Empty;
        if (function.AuthorityVersion?.StartsWith("propuesta:", StringComparison.Ordinal) == true
            && long.TryParse(function.AuthorityVersion[10..], out var queueId))
        {
            var publicId = await ExecutionQueueDependencyQuery.ReadCommitted(db).Where(x => x.Id == queueId).Select(x => (Guid?)x.PublicId).FirstOrDefaultAsync(ct).ConfigureAwait(false);
            task = publicId.HasValue ? $" (propuesta de tarea {publicId.Value})" : " (propuesta pendiente)";
        }
        return $"{(string.IsNullOrWhiteSpace(functionName) ? "Rol Agile" : functionName)} en '{entityName}'{period}{task}";
    }

    private static bool Changed(EntityEntry entry, string property) => entry.State != EntityState.Modified || entry.Property(property).IsModified;
    private static void AddId(HashSet<long> people, object? value)
    {
        if (value is long id && id > 0) people.Add(id);
    }
    private static async Task<List<T>> LoadAsync<T>(SataxisDbContext db, IQueryable<T> query, CancellationToken ct) where T : BaseEntity
    {
        var rows = await query.IgnoreQueryFilters().AsNoTracking().ToListAsync(ct).ConfigureAwait(false);
        foreach (var entry in db.ChangeTracker.Entries<T>().Where(x => x.State is EntityState.Added or EntityState.Modified or EntityState.Deleted))
        {
            rows.RemoveAll(x => x.Id == entry.Entity.Id && entry.State != EntityState.Added);
            if (entry.State != EntityState.Deleted) rows.Add(entry.Entity);
        }
        return rows;
    }
    private static bool Terminal(string status) => status is "Removido" or "Removed" or "Cancelado" or "Cancelled" or "Eliminado" or "Deleted" or "Retirado" or "Expired" or "Vencido";
    private static bool Available(string status) => !Terminal(status) && status is not ("Inactive" or "Inactivo" or "Inactiva");
    private static string String(JsonElement value, string property) => value.TryGetProperty(property, out var item) && item.ValueKind == JsonValueKind.String ? item.GetString() ?? string.Empty : string.Empty;
    private static long? Long(JsonElement value, string property) => value.TryGetProperty(property, out var item) && item.ValueKind == JsonValueKind.Number && item.TryGetInt64(out var number) ? number : null;
    private static bool Boolean(JsonElement value, string property) => value.TryGetProperty(property, out var item) && item.ValueKind == JsonValueKind.True;
    private static DateTimeOffset? Date(JsonElement value, string property) => DateTimeOffset.TryParse(String(value, property), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var date) ? date.ToUniversalTime() : null;

    private static async Task LockAsync(SataxisDbContext db, string resource, string mode, CancellationToken ct)
    {
        if (!db.Database.IsSqlServer()) return; // InMemory sólo acredita la lógica, no la exclusión.
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("La validación de funciones requiere una transacción activa.");
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            DECLARE @result int;
            EXEC @result = sys.sp_getapplock @Resource={resource}, @LockMode={mode}, @LockOwner=N'Transaction', @LockTimeout=15000;
            IF @result < 0 THROW 51020, N'No se pudo obtener la exclusión para validar funciones de Identidades. Vuelva a intentar.', 1;
            """, ct).ConfigureAwait(false);
    }
}
