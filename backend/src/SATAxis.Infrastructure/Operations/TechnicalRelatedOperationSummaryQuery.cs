using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

internal static partial class TechnicalRelatedOperationSummaryQuery
{
    internal static bool Supports(string type) => type is nameof(Account) or nameof(BusinessApplication)
        or nameof(TechnicalPlatform) or nameof(TechnicalConnection) or nameof(Connector)
        or nameof(TechnicalRole) or nameof(TechnicalPermission) or nameof(TechnicalAccessResource);

    internal static async Task<IReadOnlyDictionary<long, IReadOnlyList<GovernedOperationSummaryDto>>> LoadAsync(
        SataxisDbContext db, string type, IReadOnlyDictionary<long, Guid> owners, CancellationToken ct, bool ownAlreadyProjected = false)
    {
        if (owners.Count == 0) return new Dictionary<long, IReadOnlyList<GovernedOperationSummaryDto>>();
        if (type is nameof(Connector) or nameof(TechnicalConnection) or nameof(TechnicalPlatform))
            return new Dictionary<long, IReadOnlyList<GovernedOperationSummaryDto>>();
        var ids = owners.Keys.ToArray();
        var connectionTasks = RelatedOperationSummaryQuery.TasksForSubjects(db, nameof(AccountTechnicalConnection));
        var applicationConnectorTasks = RelatedOperationSummaryQuery.TasksForSubjects(db, nameof(BusinessApplicationConnector));
        var processTasks = RelatedOperationSummaryQuery.TasksForSubjects(db, nameof(BusinessApplicationBusinessProcess));
        var roleTasks = RelatedOperationSummaryQuery.TasksForSubjects(db, nameof(TechnicalRole));
        var permissionTasks = RelatedOperationSummaryQuery.TasksForSubjects(db, nameof(TechnicalPermission));
        var roleOperationTasks = RelatedOperationSummaryQuery.TasksForSubjects(db, nameof(TechnicalRoleOperation));
        var permissionOperationTasks = RelatedOperationSummaryQuery.TasksForSubjects(db, nameof(TechnicalPermissionOperation));
        var subjects = owners.Select(owner => new RelatedOperationSubject(owner.Key, type, owner.Key, owner.Value,
            type switch { nameof(Account) => "Cuenta", nameof(BusinessApplication) => "Aplicación", nameof(Connector) => "Conector",
                nameof(TechnicalConnection) => "Conexión", nameof(TechnicalPlatform) => "Plataforma", _ => "Acceso" }, "")).ToList();
        if (type == nameof(Account))
        {
            subjects.AddRange(await (from link in db.AccountTechnicalConnections.IgnoreQueryFilters().AsNoTracking()
                join account in db.Accounts.IgnoreQueryFilters() on link.AccountId equals account.Id
                let ownerId = account.Id
                where ids.Contains(ownerId) && connectionTasks.Any(task => task.EntityId == link.Id)
                select new RelatedOperationSubject(ownerId, nameof(AccountTechnicalConnection), link.Id, null,
                    "Conector de Cuenta", "Cuenta " + account.Username)).ToArrayAsync(ct));
        }
        if (type == nameof(BusinessApplication))
        {
            subjects.AddRange(await (from link in db.BusinessApplicationConnectors.IgnoreQueryFilters().AsNoTracking()
                join application in db.BusinessApplications.IgnoreQueryFilters() on link.BusinessApplicationId equals application.Id
                join connector in db.Connectors.IgnoreQueryFilters() on link.ConnectorId equals connector.Id
                let ownerId = application.Id
                where ids.Contains(ownerId) && applicationConnectorTasks.Any(task => task.EntityId == link.Id)
                select new RelatedOperationSubject(ownerId, nameof(BusinessApplicationConnector), link.Id, null,
                    "Vínculo de Conector", "Aplicación " + application.Name + " · Conector " + connector.Name)).ToArrayAsync(ct));
        }
        if (type == nameof(BusinessApplication))
            subjects.AddRange(await db.BusinessApplicationBusinessProcesses.IgnoreQueryFilters().AsNoTracking()
                .Where(link => ids.Contains(link.BusinessApplicationId) && processTasks.Any(task => task.EntityId == link.Id))
                .Select(link => new RelatedOperationSubject(
                    link.BusinessApplicationId, nameof(BusinessApplicationBusinessProcess), link.Id, null, "Proceso", "Proceso de negocio")).ToArrayAsync(ct));
        if (type is nameof(BusinessApplication) or nameof(TechnicalAccessResource))
        {
            subjects.AddRange(await (from role in db.TechnicalRoles.IgnoreQueryFilters().AsNoTracking()
                let ownerId = type == nameof(BusinessApplication) ? role.BusinessApplicationId : role.TechnicalAccessResourceId
                where ownerId.HasValue && ids.Contains(ownerId.Value) && roleTasks.Any(task => task.EntityId == role.Id)
                select new RelatedOperationSubject(ownerId!.Value, nameof(TechnicalRole), role.Id, role.PublicId,
                    "Rol técnico", "Rol técnico " + role.Name)).ToArrayAsync(ct));
            subjects.AddRange(await (from permission in db.TechnicalPermissions.IgnoreQueryFilters().AsNoTracking()
                let ownerId = type == nameof(BusinessApplication) ? (long?)permission.BusinessApplicationId : permission.TechnicalAccessResourceId
                where ownerId.HasValue && ids.Contains(ownerId.Value) && permissionTasks.Any(task => task.EntityId == permission.Id)
                select new RelatedOperationSubject(ownerId!.Value, nameof(TechnicalPermission), permission.Id, permission.PublicId,
                    "Permiso técnico", "Permiso técnico " + permission.Name)).ToArrayAsync(ct));
        }
        if (type == nameof(TechnicalRole))
        {
            subjects.AddRange(await db.TechnicalRoleOperations.IgnoreQueryFilters().AsNoTracking()
                .Where(link => ids.Contains(link.TechnicalRoleId) && roleOperationTasks.Any(task => task.EntityId == link.Id))
                .Select(link => new RelatedOperationSubject(link.TechnicalRoleId, nameof(TechnicalRoleOperation), link.Id, null,
                    "Operación", "Operación de Rol técnico")).ToArrayAsync(ct));
        }
        if (type == nameof(TechnicalPermission))
        {
            subjects.AddRange(await db.TechnicalPermissionOperations.IgnoreQueryFilters().AsNoTracking()
                .Where(link => ids.Contains(link.TechnicalPermissionId) && permissionOperationTasks.Any(task => task.EntityId == link.Id))
                .Select(link => new RelatedOperationSubject(link.TechnicalPermissionId, nameof(TechnicalPermissionOperation), link.Id, null,
                    "Operación", "Operación de Permiso técnico")).ToArrayAsync(ct));
        }
        await AddProposalsAsync(db, type, owners, subjects, ct);
        return await RelatedOperationSummaryQuery.LoadAsync(db, type, subjects, ct, includeOperationalJobs: true,
            ownProjectedOwners: ownAlreadyProjected ? owners.Keys.ToArray() : null);
    }
}
