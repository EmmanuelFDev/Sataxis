using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public sealed class PersonPublicBoundaryService : IPersonPublicBoundaryService
{
    private readonly SataxisDbContext _db;

    public PersonPublicBoundaryService(
        SataxisDbContext db
    )
    {
        _db = db;
    }

    public async Task<PersonWriteResolution> ResolveWriteAsync(
        SavePersonRequest request,
        CancellationToken cancellationToken = default
    )
   {
        var companyId = await PublicEntityIdResolver.ResolveIdAsync<Company>(_db, request.CompanyId, cancellationToken);
       if (request.CompanyId.HasValue && !companyId.HasValue)
        {
            return new(null, UseCaseResponse.NotFound("No se encontró la Empresa indicada."));
        }

        var costCenterId = await PublicEntityIdResolver.ResolveIdAsync<CostCenter>(_db, request.CostCenterId, cancellationToken);
       if (request.CostCenterId.HasValue && !costCenterId.HasValue)
        {
            return new(null, UseCaseResponse.NotFound("No se encontró el Centro de Costo indicado."));
        }

        return new(new Person
        {
            EmployeeNumber = request.EmployeeNumber,
            FirstName = request.FirstName,
            LastName = request.LastName,
            Email = request.Email,
            DocumentNumber = request.DocumentNumber,
            EmploymentType = request.EmploymentType,
            EmploymentStatus = request.EmploymentStatus,
            HireDate = request.HireDate,
            TerminationDate = request.TerminationDate,
            CompanyId = companyId,
            CostCenterId = costCenterId,
            Notes = request.Notes?.Trim() ?? string.Empty
        }, null);
    }

    public async Task<PersonResponse> ToResponseAsync(
        Person person,
        CancellationToken cancellationToken = default
    )
    {
        return (await ToResponsesAsync(new[] { person }, cancellationToken))[0];
    }

    public async Task<IReadOnlyList<PersonResponse>> ToResponsesAsync(
        IReadOnlyCollection<Person> people,
        CancellationToken cancellationToken = default
    )
    {
        if (people.Count == 0)
        {
            return Array.Empty<PersonResponse>();
        }

        var companyIds = people.Where(x => x.CompanyId.HasValue).Select(x => x.CompanyId!.Value).Distinct().ToArray();
        var costCenterIds = people.Where(x => x.CostCenterId.HasValue).Select(x => x.CostCenterId!.Value).Distinct().ToArray();

        var companies = await PublicIdsAsync<Company>(companyIds, cancellationToken);
        var costCenters = await PublicIdsAsync<CostCenter>(costCenterIds, cancellationToken);
        var pendingByPerson = await PendingDeletionTasksAsync(
            people.Select(x => x.Id),
            cancellationToken);
        var governedOperations = await GovernedOperationSummaryQuery.LatestByEntityAsync(
            _db,
            ModelActionExecutionPolicies.PersonEntityType,
            people.ToDictionary(person => person.Id, person => person.PublicId),
            cancellationToken);
        var pendingOperations = await EntityPendingOperationSummaryQuery.VisibleAsync(
            _db, ModelActionExecutionPolicies.PersonEntityType,
            people.ToDictionary(person => person.Id, person => person.PublicId), governedOperations, cancellationToken);
        var primaryPositions = await PersonPrimaryPositionQueries.LoadByPersonAsync(
            _db,
            people.Select(person => person.Id).Distinct().ToArray(),
            ReportReadScope.EffectiveAt ?? DateTimeOffset.UtcNow,
            cancellationToken);
        var auditUsers = await AuditActorPublicIdResolver.ResolveAsync(_db, people, cancellationToken);

        return people.Select(person => new PersonResponse(
            person.PublicId,
            person.EmployeeNumber,
            person.FirstName,
            person.LastName,
            person.FullName,
            person.Email,
            person.DocumentNumber,
            person.EmploymentType,
            person.EmploymentStatus,
            person.HireDate,
            person.TerminationDate,
            person.CompanyId.HasValue ? companies.GetValueOrDefault(person.CompanyId.Value) : null,
            person.CostCenterId.HasValue ? costCenters.GetValueOrDefault(person.CostCenterId.Value) : null,
            person.Notes,
            primaryPositions.TryGetValue(person.Id, out var primaryPosition)
                ? new PersonPrimaryPositionResponse(primaryPosition.PositionId, primaryPosition.PositionName)
                : null,
            person.CreatedAt,
            AuditActorPublicIdResolver.PublicId(person.CreatedBySysUserId, auditUsers),
            person.UpdatedAt,
            AuditActorPublicIdResolver.PublicId(person.UpdatedBySysUserId, auditUsers),
            person.DeletedAt,
            AuditActorPublicIdResolver.PublicId(person.DeletedBySysUserId, auditUsers),
            person.IsDeleted,
            pendingByPerson.ContainsKey(person.Id),
            pendingByPerson.GetValueOrDefault(person.Id),
            governedOperations.GetValueOrDefault(person.Id)
                ?? Array.Empty<GovernedOperationSummaryDto>(),
            person.RowVersion)
        {
            PendingOperations = pendingOperations.GetValueOrDefault(person.Id) ?? []
        }).ToArray();
    }

    private async Task<IReadOnlyDictionary<long, Guid?>> PendingDeletionTasksAsync(
        IEnumerable<long> internalIds,
        CancellationToken cancellationToken
    )
    {
        var personIds = internalIds.Distinct().ToArray();
        if (personIds.Length == 0)
        {
            return new Dictionary<long, Guid?>();
        }

        var pendingTasks = await _db.ExecutionQueueItems
            .AsNoTracking()
            .IgnoreQueryFilters()
            .Where(x => !x.IsDeleted
                        && x.EntityType == ModelActionExecutionPolicies.PersonEntityType
                        && x.OperationType == ExecutionOperationTypes.Delete
                        && x.EntityId.HasValue
                        && personIds.Contains(x.EntityId.Value)
                        && (x.Status == ExecutionQueueStatuses.Paused
                            || x.Status == ExecutionQueueStatuses.Scheduled
                            || x.Status == ExecutionQueueStatuses.Queued
                            || x.Status == ExecutionQueueStatuses.Retry
                            || x.Status == ExecutionQueueStatuses.Running))
            .OrderByDescending(x => x.Id)
            .Select(x => new { EntityId = x.EntityId!.Value, x.PublicId })
            .ToListAsync(cancellationToken);
        return pendingTasks
            .GroupBy(x => x.EntityId)
            .ToDictionary(x => x.Key, x => (Guid?)x.First().PublicId);
    }

    private async Task<Dictionary<long, Guid>> PublicIdsAsync<TEntity>(
        IReadOnlyCollection<long> internalIds,
        CancellationToken cancellationToken
    )
        where TEntity : PublicEntity
    {
        if (internalIds.Count == 0)
        {
            return new Dictionary<long, Guid>();
        }
        return await _db.Set<TEntity>()
            .AsNoTracking()
            .IgnoreQueryFilters()
            .Where(x => internalIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, x => x.PublicId, cancellationToken);
    }
}
