using Microsoft.EntityFrameworkCore;
using System.Data;
using System.Text.Json;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Application.Operations;
using SATAxis.Application.Abstractions;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class OrganizationTreeAdministrationService : IOrganizationTreeAdministrationService
{
    private readonly SataxisDbContext _db;
    private readonly IFormalOrganizationLifecycleService _lifecycle;
    private readonly IAccessChangeTaskApplicationService _tasks;
    private readonly IAuditWriter? _audit;
    private readonly IResourcePermissionEvaluator? _permissions;

    public OrganizationTreeAdministrationService(
        SataxisDbContext db,
        IFormalOrganizationLifecycleService lifecycle,
        IAccessChangeTaskApplicationService tasks,
        IAuditWriter? audit = null,
        IResourcePermissionEvaluator? permissions = null
    )
    {
        _db = db;
        _lifecycle = lifecycle;
        _tasks = tasks;
        _audit = audit;
        _permissions = permissions;
    }

    public async Task<OrganizationUnitAdministrationItem?> GetItemAsync(
        Guid id,
        CancellationToken cancellationToken = default
    )
    {
        var items = await GetItemsAsync(id, cancellationToken);
        return items.SingleOrDefault();
    }

    private async Task<IReadOnlyList<OrganizationUnitAdministrationItem>> GetItemsAsync(
        Guid? id,
        CancellationToken cancellationToken,
        long[]? onlyIds = null
    )
    {
        var unitRows = await (
            from unit in _db.OrganizationUnits.AsNoTracking()
            join unitType in _db.OrganizationUnitTypes.AsNoTracking() on unit.OrganizationUnitTypeId equals unitType.Id
            where !unit.IsDeleted && !unitType.IsDeleted && (!id.HasValue || unit.PublicId == id.Value)
                && (onlyIds == null || onlyIds.Contains(unit.Id))
            orderby unit.Name
            select new OrganizationUnitAdministrationRow
            {
                InternalId = unit.Id,
                Id = unit.PublicId,
                Code = unit.Code,
                Name = unit.Name,
                OrganizationUnitTypeId = unitType.PublicId,
                TypeCode = unitType.Code,
                TypeName = unitType.Name,
                CompanyId = unit.CompanyId.HasValue
                    ? _db.Companies.Where(company => company.Id == unit.CompanyId).Select(company => (Guid?)company.PublicId).FirstOrDefault()
                    : null,
                ParentOrganizationUnitId = unit.ParentOrganizationUnitId.HasValue
                    ? _db.OrganizationUnits.Where(parent => parent.Id == unit.ParentOrganizationUnitId).Select(parent => (Guid?)parent.PublicId).FirstOrDefault()
                    : null,
                ResponsiblePersonId = unit.ResponsiblePersonId.HasValue
                    ? _db.Persons.Where(person => person.Id == unit.ResponsiblePersonId).Select(person => (Guid?)person.PublicId).FirstOrDefault()
                    : null,
                Status = unit.Status,
                Description = unit.Description,
                CreatedAt = unit.CreatedAt,
                CreatedBySysUserId = unit.CreatedBySysUserId,
                UpdatedAt = unit.UpdatedAt,
                UpdatedBySysUserId = unit.UpdatedBySysUserId,
                DeletedAt = unit.DeletedAt,
                DeletedBySysUserId = unit.DeletedBySysUserId,
                IsDeleted = unit.IsDeleted,
                CreationPending = unit.CreationPending,
                RowVersion = unit.RowVersion,
                ReconciliationTaskId = ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().IgnoreQueryFilters()
                    .Where(x => !x.IsDeleted && x.EntityType == nameof(OrganizationUnit)
                        && x.EntityId == unit.Id && x.JobType == ExecutionQueueTypes.AccessModelReconciliation)
                    .OrderByDescending(x => x.Id).Select(x => (Guid?)x.PublicId).FirstOrDefault()
            }).ToListAsync(cancellationToken);

        var entityPublicIds = unitRows.ToDictionary(unit => unit.InternalId, unit => unit.Id);
        var unitIds = entityPublicIds.Keys.ToArray();
        var pendingDeletionTasks = unitIds.Length == 0
            ? new Dictionary<long, Guid>()
            : (await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().IgnoreQueryFilters()
                .Where(x => !x.IsDeleted
                            && x.EntityType == ModelActionExecutionPolicies.OrganizationUnitEntityType
                            && x.OperationType == ExecutionOperationTypes.Delete
                            && x.JobType == ExecutionQueueTypes.FormalOrganizationLifecycle
                            && x.EntityId.HasValue
                            && unitIds.Contains(x.EntityId.Value)
                            && (x.Status == ExecutionQueueStatuses.Paused
                                || x.Status == ExecutionQueueStatuses.Scheduled
                                || x.Status == ExecutionQueueStatuses.Queued
                                || x.Status == ExecutionQueueStatuses.Retry
                                || x.Status == ExecutionQueueStatuses.Running))
                .OrderByDescending(x => x.Id)
                .Select(x => new { EntityId = x.EntityId!.Value, x.PublicId })
                .ToListAsync(cancellationToken))
                .GroupBy(x => x.EntityId)
                .ToDictionary(x => x.Key, x => x.First().PublicId);
        var governedOperations = await GovernedOperationSummaryQuery.LatestByEntityAsync(
            _db,
            ModelActionExecutionPolicies.OrganizationUnitEntityType,
            entityPublicIds,
            cancellationToken);
        var pendingOperations = await EntityPendingOperationSummaryQuery.VisibleAsync(
            _db, nameof(OrganizationUnit), entityPublicIds, governedOperations, cancellationToken);
        var auditUsers = await AuditActorPublicIdResolver.ResolveAsync(
            _db,
            unitRows.SelectMany(unit => new[]
            {
                unit.CreatedBySysUserId,
                unit.UpdatedBySysUserId,
                unit.DeletedBySysUserId
            }),
            cancellationToken);

        return unitRows.Select(unit => new OrganizationUnitAdministrationItem(
            unit.Id,
            unit.Code,
            unit.Name,
            unit.OrganizationUnitTypeId,
            unit.TypeCode,
            unit.TypeName,
            unit.CompanyId,
            unit.ParentOrganizationUnitId,
            unit.ResponsiblePersonId,
            unit.Status,
            unit.Description,
            unit.CreatedAt,
            AuditActorPublicIdResolver.PublicId(unit.CreatedBySysUserId, auditUsers),
            unit.UpdatedAt,
            AuditActorPublicIdResolver.PublicId(unit.UpdatedBySysUserId, auditUsers),
            unit.DeletedAt,
            AuditActorPublicIdResolver.PublicId(unit.DeletedBySysUserId, auditUsers),
            unit.IsDeleted,
            pendingDeletionTasks.ContainsKey(unit.InternalId),
            pendingDeletionTasks.TryGetValue(unit.InternalId, out var deletionTaskId) ? (Guid?)deletionTaskId : null,
            unit.ReconciliationTaskId,
            Convert.ToBase64String(unit.RowVersion),
            governedOperations.GetValueOrDefault(unit.InternalId) ?? Array.Empty<GovernedOperationSummaryDto>()
        ) { PendingOperations = pendingOperations.GetValueOrDefault(unit.InternalId) ?? [], CreationPending = unit.CreationPending }).ToList();
    }

    public Task<UseCaseResponse> CreateAsync(OrganizationTreeNodeCommand command, CancellationToken cancellationToken = default)
        => SaveModelAsync(null, command, cancellationToken);

    public Task<PutOrganizationUnitRequest?> GetUpdateAsync(Guid id, CancellationToken cancellationToken = default)
        => _db.OrganizationUnits.AsNoTracking().Where(x => x.PublicId == id && !x.IsDeleted)
            .Select(x => new PutOrganizationUnitRequest
            {
                Code = x.Code, Name = x.Name, Description = x.Description, Status = x.Status, RowVersion = x.RowVersion,
                OrganizationUnitTypeId = _db.OrganizationUnitTypes.Where(t => t.Id == x.OrganizationUnitTypeId).Select(t => t.PublicId).First(),
                ParentId = _db.OrganizationUnits.Where(p => p.Id == x.ParentOrganizationUnitId).Select(p => (Guid?)p.PublicId).FirstOrDefault(),
                CompanyId = _db.Companies.Where(c => c.Id == x.CompanyId).Select(c => (Guid?)c.PublicId).FirstOrDefault(),
                ResponsiblePersonId = _db.Persons.Where(p => p.Id == x.ResponsiblePersonId).Select(p => (Guid?)p.PublicId).FirstOrDefault()
            }).SingleOrDefaultAsync(cancellationToken);

    public Task<UseCaseResponse> UpdateAsync(string type, Guid id, OrganizationTreeNodeCommand command, CancellationToken cancellationToken = default)
        => IsUnitType(type) ? SaveModelAsync(id, command, cancellationToken)
            : Task.FromResult(UseCaseResponse.BadRequest("Sólo se administran Unidades Organizativas en este árbol."));

    public async Task<UseCaseResponse> DeleteAsync(
        string type,
        Guid id,
        CancellationToken cancellationToken = default,
        string? operationReason = null
    )
    {
        if (!IsUnitType(type))
        {
            return UseCaseResponse.BadRequest("Sólo se administran unidades organizativas en este árbol.");
        }
        return await _lifecycle.DeleteOrganizationUnitAsync(id, cancellationToken, operationReason);
    }

    private async Task<(UseCaseResponse? Error, ResolvedOrganizationTreeNodeCommand? Value)> ResolveAsync(
        OrganizationTreeNodeCommand command,
        long? currentId,
        long? currentTypeId,
        CancellationToken cancellationToken
    )
    {
        if (string.IsNullOrWhiteSpace(command.Code) || string.IsNullOrWhiteSpace(command.Name))
        {
            return (UseCaseResponse.BadRequest("Código y nombre son obligatorios."), null);
        }
        if (!IsConfiguredStatus(command.Status))
        {
            return (UseCaseResponse.BadRequest("El estado debe ser Active o Inactive."), null);
        }
        if (command.OrganizationUnitTypeId == Guid.Empty)
        {
            return (UseCaseResponse.BadRequest("El tipo de unidad organizativa es obligatorio."), null);
        }

        var unitType = await _db.OrganizationUnitTypes.AsNoTracking()
            .FirstOrDefaultAsync(x => x.PublicId == command.OrganizationUnitTypeId && !x.IsDeleted, cancellationToken);
        var retainsCurrentType = unitType is not null && currentTypeId == unitType.Id;
        if (unitType is null || unitType.CreationPending || (!retainsCurrentType && !IsActiveStatus(unitType.Status)))
        {
            return (UseCaseResponse.BadRequest("El tipo de unidad organizativa no existe o está inactivo."), null);
        }

        long? companyId;
        if (!currentId.HasValue)
        {
            if (command.CompanyId.HasValue && command.CompanyId.Value != DefaultCompanyDefinition.PublicId)
            {
                return (UseCaseResponse.BadRequest(
                    "Las nuevas Unidades Organizativas deben usar la Empresa predeterminada de la instalación."), null);
            }

            companyId = await _db.Companies.AsNoTracking()
                .Where(x => x.PublicId == DefaultCompanyDefinition.PublicId && !x.IsDeleted)
                .Select(x => (long?)x.Id)
                .SingleOrDefaultAsync(cancellationToken);
            if (!companyId.HasValue)
            {
                return (UseCaseResponse.BadRequest(
                    "No existe la Empresa predeterminada de la instalación. No se puede crear la Unidad Organizativa."), null);
            }
        }
        else if (command.CompanyId.HasValue)
        {
            companyId = await _db.Companies.AsNoTracking()
                .Where(x => x.PublicId == command.CompanyId && !x.IsDeleted)
                .Select(x => (long?)x.Id)
                .FirstOrDefaultAsync(cancellationToken);
            if (!companyId.HasValue)
            {
                return (UseCaseResponse.BadRequest("La empresa no existe."), null);
            }
        }
        else
        {
            companyId = null;
        }
        if (unitType.CompanyId.HasValue && unitType.CompanyId != companyId)
            return (UseCaseResponse.BadRequest("El Tipo de Unidad Organizativa no corresponde a la Empresa seleccionada."), null);
        long? parentId = null;
        if (command.ParentId.HasValue)
        {
            var parent = await _db.OrganizationUnits.AsNoTracking()
                .FirstOrDefaultAsync(x => x.PublicId == command.ParentId && !x.IsDeleted, cancellationToken);
            if (parent is null || parent.CreationPending)
            {
                return (UseCaseResponse.BadRequest("La unidad superior no existe."), null);
            }
            parentId = parent.Id;
            if (parentId == currentId)
            {
                return (UseCaseResponse.BadRequest("Una unidad no puede ser su propia unidad superior."), null);
            }
            if (currentId.HasValue && await IsDescendantAsync(_db, currentId.Value, parent.Id, cancellationToken))
            {
                return (UseCaseResponse.BadRequest("La unidad superior no puede ser descendiente de la unidad editada."), null);
            }
        }

        var normalizedCode = command.Code.Trim();
        var duplicate = await _db.OrganizationUnits.AsNoTracking().AnyAsync(
            x => !x.IsDeleted && (!currentId.HasValue || x.Id != currentId.Value) && x.CompanyId == companyId && x.Code == normalizedCode,
            cancellationToken);
        if (duplicate)
        {
            return (UseCaseResponse.Conflict("Ya existe una unidad vigente con ese código en el ámbito indicado."), null);
        }

        long? responsiblePersonId = null;
        if (command.ResponsiblePersonId.HasValue)
        {
            responsiblePersonId = await _db.Persons.AsNoTracking()
                .Where(x => x.PublicId == command.ResponsiblePersonId && !x.IsDeleted)
                .Select(x => (long?)x.Id)
                .FirstOrDefaultAsync(cancellationToken);
            if (!responsiblePersonId.HasValue)
            {
                return (UseCaseResponse.BadRequest("La identidad responsable no existe."), null);
            }
        }

        return (null, new ResolvedOrganizationTreeNodeCommand(unitType.Id, parentId, companyId, responsiblePersonId));
    }

    internal static async Task<bool> IsDescendantAsync(
        SataxisDbContext db,
        long unitId,
        long possibleDescendantId,
        CancellationToken cancellationToken
    )
    {
        var next = possibleDescendantId;
        var visited = new HashSet<long>();
        while (visited.Add(next))
        {
            var parentId = await db.OrganizationUnits.AsNoTracking()
                .Where(x => x.Id == next && !x.IsDeleted)
                .Select(x => x.ParentOrganizationUnitId)
                .FirstOrDefaultAsync(cancellationToken);
            if (!parentId.HasValue)
            {
                return false;
            }
            if (parentId == unitId)
            {
                return true;
            }
            next = parentId.Value;
        }
        return true;
    }

    private Task<bool> HasPendingDeletionAsync(
        long unitId,
        CancellationToken cancellationToken
    )
    {
        return ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().IgnoreQueryFilters().AnyAsync(
            x => !x.IsDeleted
                 && x.EntityType == ModelActionExecutionPolicies.OrganizationUnitEntityType
                 && x.OperationType == ExecutionOperationTypes.Delete
                            && x.JobType == ExecutionQueueTypes.FormalOrganizationLifecycle
                 && x.EntityId == unitId
                 && (x.Status == ExecutionQueueStatuses.Paused
                     || x.Status == ExecutionQueueStatuses.Scheduled
                     || x.Status == ExecutionQueueStatuses.Queued
                     || x.Status == ExecutionQueueStatuses.Retry
                     || x.Status == ExecutionQueueStatuses.Running),
            cancellationToken);
    }

    private static bool IsUnitType(
        string? type
    )
    {
        return string.IsNullOrWhiteSpace(type)
           || type.Equals("unit", StringComparison.OrdinalIgnoreCase)
           || type.Equals("orgUnit", StringComparison.OrdinalIgnoreCase)
           || type.Equals("organizationUnit", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsActiveStatus(
        string? value
    )
    {
        return string.IsNullOrWhiteSpace(value)
           || value.Equals("Active", StringComparison.OrdinalIgnoreCase)
           || value.Equals("Enabled", StringComparison.OrdinalIgnoreCase)
           || value.Equals("Activo", StringComparison.OrdinalIgnoreCase)
           || value.Equals("Activa", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsConfiguredStatus(string? value)
    {
        return value?.Equals("Active", StringComparison.OrdinalIgnoreCase) == true
            || value?.Equals("Inactive", StringComparison.OrdinalIgnoreCase) == true;
    }

    private static string NormalizeStatus(
        string? value
    )
    {
        return IsActiveStatus(value) ? "Active" : "Inactive";
    }

    private sealed class OrganizationUnitAdministrationRow
    {
        public long InternalId { get; init; }
        public Guid Id { get; init; }
        public string Code { get; init; } = string.Empty;
        public string Name { get; init; } = string.Empty;
        public Guid OrganizationUnitTypeId { get; init; }
        public string TypeCode { get; init; } = string.Empty;
        public string TypeName { get; init; } = string.Empty;
        public Guid? CompanyId { get; init; }
        public Guid? ParentOrganizationUnitId { get; init; }
        public Guid? ResponsiblePersonId { get; init; }
        public string Status { get; init; } = string.Empty;
        public string Description { get; init; } = string.Empty;
        public DateTimeOffset CreatedAt { get; init; }
        public long? CreatedBySysUserId { get; init; }
        public DateTimeOffset? UpdatedAt { get; init; }
        public long? UpdatedBySysUserId { get; init; }
        public DateTimeOffset? DeletedAt { get; init; }
        public long? DeletedBySysUserId { get; init; }
        public bool IsDeleted { get; init; }
        public bool CreationPending { get; init; }
        public byte[] RowVersion { get; init; } = Array.Empty<byte>();
        public Guid? ReconciliationTaskId { get; init; }
    }

    private sealed record ResolvedOrganizationTreeNodeCommand(
        long OrganizationUnitTypeId,
        long? ParentId,
        long? CompanyId,
        long? ResponsiblePersonId
    );
}
