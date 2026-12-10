using SATAxis.Application.Auth;
using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

internal sealed record PersonLinkedUserLifecycle(Guid UserId, byte[] RowVersion, string Operation, bool RestoreOnReturn, bool MutatesUser)
{
    private const string AutomaticDeactivation = "DeactivateLinkedUserForIdentity";

    internal IReadOnlyList<string> RequiredPermissions() => MutatesUser
        ? [SysUserPermissions.Read, ResourcePermissionCatalog.Key(nameof(SysUser), Operation)]
        : [];

    internal static async Task<PersonLinkedUserLifecycle?> PrepareAsync(SataxisDbContext db, Person person,
        string? nextStatus, bool removeIdentity, string? requestedAction, bool canManageUser, Guid? actor, CancellationToken ct,
        IResourcePermissionEvaluator? permissions = null)
    {
        var user = await db.SysUsers.AsNoTracking().SingleOrDefaultAsync(x => x.PersonId == person.Id, ct);
        if (user is null) return null;
        var terminal = removeIdentity || PersonEmploymentStatuses.IsTerminated(nextStatus);
        var reactivate = !terminal && PersonEmploymentStatuses.IsActive(nextStatus);
        string operation;
        if (terminal)
        {
            operation = requestedAction is ExecutionOperationTypes.Deactivate or ExecutionOperationTypes.Delete
                ? requestedAction : throw new ValidationException("Elegí desactivar o eliminar el Usuario del Sistema vinculado.");
        }
        else if (reactivate)
        {
            if (user.IsActive || PersonEmploymentStatuses.IsTerminated(person.EmploymentStatus)
                || !await ShouldRestoreAsync(db, user, person.PublicId, ct)) return null;
            operation = ExecutionOperationTypes.Activate;
        }
        else operation = ExecutionOperationTypes.Deactivate;

        var mutatesUser = operation != ExecutionOperationTypes.Deactivate || user.IsActive;
        if (mutatesUser)
        {
            if (permissions is not null)
                await SecurityDefinitionPermissions.RequireAsync(permissions, nameof(SysUser), [operation], ct);
            else if (!canManageUser)
                throw new ValidationException("La operación requiere permiso para administrar el Usuario del Sistema vinculado.");
        }
        if (operation == ExecutionOperationTypes.Delete && user.PublicId == actor)
            throw new ValidationException("El Usuario del Sistema autenticado no se puede eliminar a sí mismo.");
        await RequireAllowedAsync(db, user, operation, ct);
        return new(user.PublicId, user.RowVersion, operation, !terminal && !reactivate, mutatesUser);
    }

    internal static PersonLinkedUserLifecycle? Read(string payload)
    {
        using var json = JsonDocument.Parse(payload);
        return json.RootElement.TryGetProperty("linkedUserCommandJson", out var value) && value.ValueKind == JsonValueKind.String
            ? JsonSerializer.Deserialize<PersonLinkedUserLifecycle>(value.GetString()!) : null;
    }

    internal static async Task ApplyAsync(SataxisDbContext db, IAuditWriter audit, Person person,
        PersonLinkedUserLifecycle? command, CancellationToken ct)
    {
        if (command is null) return;
        var user = await db.SysUsers.SingleOrDefaultAsync(x => x.PersonId == person.Id, ct);
        if (user is null || user.PublicId != command.UserId || !user.RowVersion.AsSpan().SequenceEqual(command.RowVersion))
            throw new InvalidOperationException("Cambió el Usuario vinculado a la Identidad. Revisá y solicitá nuevamente la operación.");
        await RequireAllowedAsync(db, user, command.Operation, ct);
        var wasActive = user.IsActive;
        var activated = command.Operation == ExecutionOperationTypes.Activate;
        if (command.Operation == ExecutionOperationTypes.Deactivate && !wasActive) return;
        user.IsActive = activated;
        if (command.Operation == ExecutionOperationTypes.Delete)
        {
            user.IsDeleted = true;
            user.DeletedAt = DateTimeOffset.UtcNow;
        }
        user.UpdatedAt = DateTimeOffset.UtcNow;
        var action = command.RestoreOnReturn ? AutomaticDeactivation : command.Operation;
        await audit.WriteAsync(action, nameof(SysUser), user.PublicId,
            oldValues: new { IsActive = wasActive }, newValues: new { user.IsActive, user.IsDeleted, IdentityId = person.PublicId },
            cancellationToken: ct, module: "Seguridad interna", category: "Autorización",
            message: "El Worker aplicó el cambio del Usuario vinculado a la Identidad.");
    }

    internal static async Task<bool> ShouldRestoreAsync(SataxisDbContext db, SysUser user, Guid personId, CancellationToken ct)
    {
        var history = await db.AuditLogs.AsNoTracking().Where(x => x.TargetEntityType == nameof(SysUser)
                && x.TargetEntityPublicId == user.PublicId && x.Result == "Success"
                && (x.Action == AutomaticDeactivation || x.Action == "Update" || x.Action == "Activate" || x.Action == "Deactivate" || x.Action == "Delete"))
            .OrderByDescending(x => x.Id).Select(x => new { x.Action, x.NewValuesJson }).ToListAsync(ct);
        foreach (var entry in history)
        {
            using var json = JsonDocument.Parse(entry.NewValuesJson);
            if (entry.Action == AutomaticDeactivation)
                return (json.RootElement.TryGetProperty("IdentityId", out var id) || json.RootElement.TryGetProperty("identityId", out id))
                    && id.TryGetGuid(out var identityId) && identityId == personId;
            if (entry.Action != "Update") return false;
            if (json.RootElement.TryGetProperty("UpdateIntent", out var intent) && intent.ValueKind == JsonValueKind.Object
                && (intent.TryGetProperty("ChangedProperties", out var changes) || intent.TryGetProperty("changedProperties", out changes))
                && changes.EnumerateArray().Any(x => x.GetString() is "isActive" or "personId")) return false;
        }
        return false;
    }

    private static async Task RequireAllowedAsync(SataxisDbContext db, SysUser user, string operation, CancellationToken ct)
    {
        if (await GovernedCatalogCommand.PendingAsync(db, nameof(SysUser), user.Id, ct))
            throw new ValidationException("El Usuario del Sistema vinculado tiene otro cambio pendiente.");
        if (operation == ExecutionOperationTypes.Delete && await db.SysUserRoles.AnyAsync(x => x.SysUserId == user.Id && x.IsSystemAssignment, ct))
            throw new ValidationException("El Usuario del Sistema bootstrap no se puede eliminar.");
        if (operation == ExecutionOperationTypes.Activate || !user.IsActive && operation != ExecutionOperationTypes.Delete) return;
        var data = new EfApplicationDataSession(db);
        if (await SysSecurityLifecycleRules.HasEffectiveAdministratorAfterAsync(data, cancellationToken: ct)
            && !await SysSecurityLifecycleRules.HasEffectiveAdministratorAfterAsync(data, excludedSysUserIds: [user.Id], cancellationToken: ct))
            throw new ValidationException("La operación dejaría al sistema sin un administrador efectivo.");
    }
}
