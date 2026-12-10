using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class PersonAccessExclusionService(SataxisDbContext db, IAuditWriter audit) : IPersonAccessExclusionService
{
    private sealed record Candidate(AccessExclusionTarget Key, long Id, string Name, string Code, string? Application,
        string[] Sources, string[] OtherSources, bool Available)
    {
        internal bool Is(PersonAccessExclusion rule) => Key.Kind switch
        {
            "LaborRole" => rule.LaborRoleId == Id, "TechnicalRole" => rule.TechnicalRoleId == Id,
            "TechnicalPermission" => rule.TechnicalPermissionId == Id, _ => false
        };
        internal PersonAccessExclusion New(ExclusionKey key, string reason)
        {
            var row = key.New();
            row.Reason = reason;
            if (Key.Kind == "LaborRole") row.LaborRoleId = Id;
            else if (Key.Kind == "TechnicalRole") row.TechnicalRoleId = Id;
            else row.TechnicalPermissionId = Id;
            return row;
        }
    }

    private sealed record Review(AccessExclusionPreview Preview, PolicyAccessReconciliationScope Scope,
        PersonAccessExclusion[] Desired, PersonAccessExclusion[] Existing, PersonAccessExclusion[] All);

    private async Task<long> PersonAsync(Guid? id, CancellationToken ct)
    {
        if (!id.HasValue) return 0;
        var person = await db.Persons.AsNoTracking().Where(p => p.PublicId == id && !p.IsDeleted && !p.CreationPending).Select(p => p.Id).SingleOrDefaultAsync(ct);
        return person > 0 ? person : throw new KeyNotFoundException("La Identidad no está disponible.");
    }

    public async Task<AccessExclusionPreview> PreviewAsync(PersonAccessExclusionRequest request, CancellationToken ct)
    {
        var person = await PersonAsync(request.PersonId, ct);
        var context = await ExclusionContext.ResolveAsync(db, request, person, false, ct);
        return (await ReviewAsync(db, context, request.Selection, ct)).Preview;
    }

    public async Task<Guid?> SaveAsync(PersonAccessExclusionRequest request, CancellationToken ct)
    {
        try { return await SaveCoreAsync(request, ct); }
        catch (DbUpdateConcurrencyException)
        {
            throw new Application.Common.ResourceVersionConflictException("El contexto cambió. Actualice la vista previa antes de guardar.");
        }
    }

    private async Task<Guid?> SaveCoreAsync(PersonAccessExclusionRequest request, CancellationToken ct)
    {
        var person = await PersonAsync(request.PersonId, ct);
        if (person <= 0 || request.Selection is not { } selection || string.IsNullOrEmpty(selection.Version))
            throw new ArgumentException("Revise la vista previa de la asignación antes de guardar.");
        return await SataxisEfTransaction.ExecuteAsync<Guid?>(db, async token =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(db, token);
            await PersonFunctionPolicyPersistence.AcquirePersonAsync(db, person, token);
            await PersonDefinitionModelCommand.RequireNoPendingAsync(db, person, token);
            var context = await ExclusionContext.ResolveAsync(db, request, person, true, token);
            var review = await ReviewAsync(db, context, selection, token);
            if (review.Preview.Version != selection.Version)
                throw new DbUpdateConcurrencyException("Cambió la asignación o su composición. Revise los cambios antes de guardar.");
            if (review.All.Any(r => r.PendingAgileAssignmentId.HasValue || r.PendingPositionAssignmentId.HasValue))
            {
                await AccessExclusionRules.ConsolidateAsync(db, person, DateTimeOffset.UtcNow, token);
                review = await ReviewAsync(db, context, selection, token);
            }
            await StoreAsync(db, context, review, selection, token);
            var assignmentId = await AssignmentPublicIdAsync(db, context, token);
            Guid? task = null;
            // El inicio ya tiene su propia reconciliación acotada por la asignación.
            // Se evalúa con las reglas preparadas. Otra tarea de Persona sobreviviría a su cancelación.
            if (!context.Scheduled && review.Scope.HasTechnicalTargets)
            {
                var queue = await PersonDefinitionContinuation.EnqueueExclusionAsync(db, person, context.At,
                    review.Scope, selection.Reason.Trim(), assignmentId, token);
                task = queue.PublicId;
            }
            await RecordAsync(db, audit, context, review, selection, task, assignmentId, token);
            await db.SaveChangesAsync(token);
            return task;
        }, ct, IsolationLevel.Serializable);
    }

    internal static async Task<IReadOnlyList<PersonAccessExclusion>> ProjectAsync(SataxisDbContext db,
        ExclusionContext context, AccessExclusionSelection selection, CancellationToken ct)
    {
        var review = await ReviewAsync(db, context, selection, ct);
        if (review.Preview.Warning is not null) throw new ValidationException(review.Preview.Warning);
        if (string.IsNullOrWhiteSpace(selection.Reason) || selection.Reason.Trim().Length > 2000)
            throw new ValidationException("Indique un motivo de hasta 2000 caracteres para las exclusiones.");
        if (string.IsNullOrWhiteSpace(selection.Version) || review.Preview.Version != selection.Version)
            throw new Application.Common.ResourceVersionConflictException("Actualice la vista previa de las exclusiones.");
        var active = await AccessExclusionRules.AtAsync(db, context.Key.Person, context.At, ct);
        return [.. active.Where(x => ExclusionKey.Of(x) != context.Key), .. review.Desired];
    }

    internal static async Task ApplyInitialAsync(SataxisDbContext db, ExclusionContext context,
        AccessExclusionSelection selection, CancellationToken ct, IAuditWriter? writer, long? parentId = null)
    {
        var draft = context with { Assignment = null, Version = "" };
        var review = await ReviewAsync(db, draft, selection, ct);
        if (string.IsNullOrWhiteSpace(selection.Version) || selection.Version != review.Preview.Version)
            throw new DbUpdateConcurrencyException("Cambió la composición de la asignación. Revise las exclusiones.");
        parentId ??= db.PersonDefinitionExecution?.TaskId;
        var parent = parentId.HasValue
            ? await ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking()
                .Where(q => q.Id == parentId).Select(q => new { q.PublicId, q.RequestedBySysUserId }).SingleOrDefaultAsync(ct)
            : null;
        await StoreAsync(db, context, review, selection, ct, parent?.RequestedBySysUserId);
        if (writer is not null && db.PersonDefinitionExecution is not { Applying: false })
            await RecordAsync(db, writer, context, review, selection, parent?.PublicId,
                await AssignmentPublicIdAsync(db, context, ct), ct);
    }

    private static async Task StoreAsync(SataxisDbContext db, ExclusionContext context, Review review,
        AccessExclusionSelection selection, CancellationToken ct, long? requestedBy = null)
    {
        if (string.IsNullOrWhiteSpace(selection.Reason) || selection.Reason.Trim().Length > 2000)
            throw new ValidationException("Indique un motivo de hasta 2000 caracteres para las exclusiones.");
        if (review.Preview.Warning is not null) throw new ValidationException(review.Preview.Warning);
        var existing = review.All.Where(r => ExclusionKey.Of(r) == context.Key).ToArray();
        var priorRules = existing.Where(r => r.PendingAgileAssignmentId == null && r.PendingPositionAssignmentId == null).ToArray();
        var pending = existing.Where(r => context.Assignment.HasValue && (context.Key.Position.HasValue
            ? r.PendingPositionAssignmentId == context.Assignment : r.PendingAgileAssignmentId == context.Assignment)).ToArray();
        // Para el segundo tramo partir del resultado de los tramos anteriores, sin copiar sus decisiones.
        var stable = context.Scheduled
            ? (await AccessExclusionRules.AtAsync(db, context.Key.Person, context.At, ct, ignoreAssignment: context.Assignment,
                ignoreAgile: context.Key.Role.HasValue)).Where(x => ExclusionKey.Of(x) == context.Key).ToArray()
            : priorRules;
        static (long?, long?, long?) Target(PersonAccessExclusion r) => (r.LaborRoleId, r.TechnicalRoleId, r.TechnicalPermissionId);
        var desired = review.Desired.Select(Target).ToHashSet();
        var reason = selection.Reason.Trim();
        var additions = review.Desired.Where(r => !stable.Any(s => Target(s) == Target(r))).ToList();
        var retire = pending.ToList();
        foreach (var prior in stable.Where(r => !desired.Contains(Target(r))))
        {
            if (!context.Scheduled) retire.Add(prior);
            else
            {
                var removal = context.Key.New();
                removal.TechnicalRoleId = prior.TechnicalRoleId;
                removal.TechnicalPermissionId = prior.TechnicalPermissionId;
                removal.LaborRoleId = prior.LaborRoleId;
                removal.Reason = reason;
                removal.WithdrawsId = prior.Id;
                additions.Add(removal);
            }
        }
        foreach (var row in retire)
        {
            var tracked = db.PersonAccessExclusions.Local.FirstOrDefault(x => x.Id == row.Id) ?? db.Attach(row).Entity;
            tracked.IsDeleted = true;
            tracked.DeletedAt = DateTimeOffset.UtcNow;
            tracked.RemovalReason = reason;
        }
        if (retire.Count > 0) await db.SaveChangesAsync(ct);
        foreach (var row in additions)
        {
            if (context.Scheduled)
            {
                if (context.Key.Position.HasValue) row.PendingPositionAssignmentId = context.Assignment;
                else row.PendingAgileAssignmentId = context.Assignment;
            }
            // El solicitante de la asignación prepara la regla. La auditoría conserva al ejecutor real.
            row.CreatedBySysUserId = requestedBy;
            db.PersonAccessExclusions.Add(row);
        }
        await db.SaveChangesAsync(ct);
    }

    private static async Task<Review> ReviewAsync(SataxisDbContext db, ExclusionContext context,
        AccessExclusionSelection? selection, CancellationToken ct)
    {
        var person = context.Key.Person;
        var all = await db.PersonAccessExclusions.AsNoTracking().Where(x => !x.IsDeleted && x.PersonId == person).ToArrayAsync(ct);
        var active = await AccessExclusionRules.AtAsync(db, person, context.At, ct);
        var existing = active.Where(r => ExclusionKey.Of(r) == context.Key).ToArray();
        var others = active.Except(existing).ToArray();
        var candidates = await CandidatesAsync(db, context, existing, ct);
        var chosen = selection?.Targets?.ToHashSet() ?? candidates.Where(c => existing.Any(c.Is)).Select(c => c.Key).ToHashSet();
        if (selection is not null && (selection.Targets is null || chosen.Count != selection.Targets.Count ||
            chosen.Any(k => !candidates.Any(c => c.Key == k && (c.Available || existing.Any(c.Is))))))
            throw new ArgumentException("Revise los elementos seleccionados. Alguno está repetido o no pertenece a esta asignación.");
        var desired = candidates.Where(c => chosen.Contains(c.Key)).Select(c => c.New(context.Key, selection?.Reason?.Trim() ?? "")).ToArray();
        async Task<ExclusionImpact> Evaluate(IReadOnlyList<PersonAccessExclusion> rules)
        {
            var calculator = new EffectiveAccessCalculationService(db) { ProposedExclusions = rules };
            var calculation = context.Assignment is not null || context.Inactive
                ? await calculator.CalculateAsync(person, context.At, ct)
                : await calculator.CalculateExpectedForNewIdentityAsync(new Person { EmploymentStatus = "Active" },
                    context.At, context.Pair is long pair ? new(pair, null) : null, null, context.Agile, ct);
            return await ExclusionImpact.ResolveAsync(db, calculation, ct, o => AccessExclusionRules.Matches(context.Key.New(), o));
        }
        var before = await Evaluate(active);
        var after = await Evaluate([.. others, .. desired]);
        var proposedChanges = ExclusionImpact.Delta(before.Scope, after.Scope);
        var delta = proposedChanges;
        var retained = 0;
        if (person > 0 && (delta.TechnicalRoleIds.Count > 0 || delta.TechnicalPermissionIds.Count > 0))
        {
            var other = await ExclusionImpact.ResolveAsync(db, await new EffectiveAccessCalculationService(db)
                .CalculateAsync(person, context.At, ct), ct, o => !AccessExclusionRules.Matches(context.Key.New(), o));
            retained = delta.TechnicalRoleIds.Intersect(other.Scope.TechnicalRoleIds).Count()
                + delta.TechnicalPermissionIds.Intersect(other.Scope.TechnicalPermissionIds).Count();
            if (retained > 0)
            {
                PolicyAccessReconciliationScope Independent(PolicyAccessReconciliationScope scope) =>
                    new([], scope.TechnicalRoleIds.Except(other.Scope.TechnicalRoleIds).ToArray(),
                        scope.TechnicalPermissionIds.Except(other.Scope.TechnicalPermissionIds).ToArray());
                delta = ExclusionImpact.Delta(Independent(before.Scope), Independent(after.Scope));
            }
        }
        var changes = await ChangesAsync(db, person, proposedChanges, delta, candidates, ct);
        var options = candidates.Select(c => new AccessExclusionOption(c.Key.Kind, c.Key.Id, c.Name, c.Code, c.Application,
            c.Sources, existing.Any(c.Is), c.Available, c.OtherSources,
            c.Key.Kind == "TechnicalPermission" ? after.Blocked.GetValueOrDefault(c.Id) : null)).ToArray();
        var version = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(System.Text.Json.JsonSerializer.Serialize(new
        {
            context.Version, Scheduled = context.Assignment != null && context.Scheduled, context.Inactive,
            Rules = all.Where(x => ExclusionKey.Of(x) == context.Key).OrderBy(x => x.Id).Select(x => new { x.PublicId, x.RowVersion }),
            Candidates = options.OrderBy(x => x.Id).Select(x => new { x.Id, x.Kind, x.Available, x.Sources, Other = context.Assignment.HasValue ? x.OtherSources : null }),
            Roles = before.Scope.TechnicalRoleIds.Order(), Permissions = before.Scope.TechnicalPermissionIds.Order(),
            Paths = candidates.OrderBy(x => x.Key.Id).Select(x => new { x.Key, x.Application, x.Name, x.Code })
        }))));
        var warning = after.Blocked.Count == 0 ? null :
            $"La plataforma concede el permiso dentro del rol {string.Join(", ", after.Blocked.Values.Distinct())}. Revise la exclusión del rol completo.";
        return new(new(version, options, delta.GrantTechnicalRoleIds!.Count + delta.GrantTechnicalPermissionIds!.Count,
            delta.RemovedTechnicalRoleIds!.Count + delta.RemovedTechnicalPermissionIds!.Count, retained, context.At, context.Scheduled, warning, changes,
            !after.Scope.HasTechnicalTargets && context.Key.Role.HasValue && desired.Length > 0, context.Inactive),
            delta, desired, existing, all);
    }
}
