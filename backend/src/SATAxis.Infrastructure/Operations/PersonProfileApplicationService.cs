using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SATAxis.Application.Operations;
using SATAxis.Application.ReadModels;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

public sealed class PersonProfileApplicationService : IPersonProfileApplicationService
{
    private readonly SataxisDbContext _db;
    private readonly IPlatformOperationalReadStore _operationalReadStore;
    private readonly ILogger<PersonProfileApplicationService> _logger;
    private readonly IAccessChangeTaskApplicationService _accessTasks;

    public PersonProfileApplicationService(
        SataxisDbContext db,
        IPlatformOperationalReadStore operationalReadStore,
        ILogger<PersonProfileApplicationService> logger,
        IAccessChangeTaskApplicationService accessTasks
    )
    {
        _db = db;
        _operationalReadStore = operationalReadStore;
        _logger = logger;
        _accessTasks = accessTasks;
    }

    public async Task<UseCaseResponse> GetAsync(
        Guid? id,
        string? email,
        string? employeeNumber,
        CancellationToken cancellationToken = default
    )
    {
        var person = await ResolvePersonAsync(id, email, employeeNumber, cancellationToken);
        if (person is null)
        {
            return UseCaseResponse.Ok(EmptyProfile());
        }

        var now = DateTimeOffset.UtcNow;
        var company = person.CompanyId.HasValue
            ? await _db.Companies.AsNoTracking()
                .Where(x => !x.IsDeleted && x.Id == person.CompanyId.Value)
                .Select(x => new { id = x.PublicId, x.Code, x.Name })
                .FirstOrDefaultAsync(cancellationToken)
            : null;
        var costCenter = person.CostCenterId.HasValue
            ? await _db.CostCenters.AsNoTracking()
                .Where(x => !x.IsDeleted && x.Id == person.CostCenterId.Value)
                .Select(x => new { id = x.PublicId, x.Code, x.Name })
                .FirstOrDefaultAsync(cancellationToken)
            : null;
        var organizationalAssignmentRows = await (
            from assignment in _db.PersonOrganizationalAssignments.AsNoTracking().IgnoreQueryFilters()
            join unitPosition in _db.OrganizationUnitPositions.AsNoTracking().IgnoreQueryFilters() on assignment.OrganizationUnitPositionId equals unitPosition.Id
            join unit in _db.OrganizationUnits.AsNoTracking().IgnoreQueryFilters() on unitPosition.OrganizationUnitId equals unit.Id
            join unitType in _db.OrganizationUnitTypes.AsNoTracking().IgnoreQueryFilters() on unit.OrganizationUnitTypeId equals unitType.Id
            join position in _db.Positions.AsNoTracking().IgnoreQueryFilters() on unitPosition.PositionId equals position.Id
            where !assignment.IsDeleted && assignment.PersonId == person.Id
            orderby assignment.IsPrimary descending, unit.Name, position.Name
            select new
            {
                id = assignment.PublicId,
                organizationUnitPositionId = unitPosition.PublicId,
                InternalOrganizationUnitPositionId = unitPosition.Id,
                organizationUnitId = unit.PublicId,
                organizationUnitCode = unit.Code,
                organizationUnitName = unit.Name,
                organizationUnitTypeId = unitType.PublicId,
                organizationUnitTypeCode = unitType.Code,
                organizationUnitTypeName = unitType.Name,
                positionId = position.PublicId,
                InternalPositionId = position.Id,
                positionCode = position.Code,
                positionName = position.Name,
                positionResponsiblePersonId = position.ResponsiblePerson == null ? (Guid?)null : position.ResponsiblePerson.PublicId,
                positionResponsiblePersonName = position.ResponsiblePerson == null ? null
                    : (position.ResponsiblePerson.FirstName + " " + position.ResponsiblePerson.LastName).Trim(),
                name = position.Name,
                code = position.Code,
                assignment.IsPrimary,
                status = assignment.ValidFrom > now
                    ? "Programada"
                    : assignment.ValidTo.HasValue && assignment.ValidTo <= now
                        ? string.IsNullOrEmpty(assignment.ClosureReason) ? "Vencida" : "Finalizada"
                        : "Vigente",
                assignment.AssignmentSource,
                assignment.ClosureReason,
                assignment.ValidFrom,
                assignment.ValidTo,
                position.Criticality,
                isHistorical = assignment.ValidTo.HasValue && assignment.ValidTo <= now
                               || unitPosition.IsDeleted
                               || unit.IsDeleted
                               || position.IsDeleted,
                organizationUnitPositionDeleted = unitPosition.IsDeleted,
                organizationUnitDeleted = unit.IsDeleted,
                organizationUnitTypeDeleted = unitType.IsDeleted,
                positionDeleted = position.IsDeleted,
                isActive = assignment.ValidFrom <= now
                           && (!assignment.ValidTo.HasValue || assignment.ValidTo > now)
                           && !unitPosition.IsDeleted
                           && !unit.IsDeleted
                           && !position.IsDeleted
            }).ToListAsync(cancellationToken);

        var primaryAssignmentRow = organizationalAssignmentRows.FirstOrDefault(x => x.IsPrimary && x.isActive)
                                   ?? organizationalAssignmentRows.FirstOrDefault(x => x.isActive);
        var activeAssignments = organizationalAssignmentRows.Where(x => x.isActive).ToList();
        var activePositionIds = activeAssignments.Select(x => x.InternalPositionId).Distinct().ToList();
        var activeUnitPositionIds = activeAssignments.Select(x => x.InternalOrganizationUnitPositionId).Distinct().ToList();
        var organizationalAssignments = organizationalAssignmentRows.Select(x => new
        {
            x.id,
            x.organizationUnitPositionId,
            x.organizationUnitId,
            x.organizationUnitCode,
            x.organizationUnitName,
            x.organizationUnitTypeId,
            x.organizationUnitTypeCode,
            x.organizationUnitTypeName,
            x.positionId,
            x.positionCode,
            x.positionName,
            x.positionResponsiblePersonId,
            x.positionResponsiblePersonName,
            x.name,
            x.code,
            x.IsPrimary,
            x.status,
            x.AssignmentSource,
            x.ClosureReason,
            x.ValidFrom,
            x.ValidTo,
            x.Criticality,
            x.isHistorical,
            x.organizationUnitPositionDeleted,
            x.organizationUnitDeleted,
            x.organizationUnitTypeDeleted,
            x.positionDeleted,
            x.isActive
        }).ToList();
        var primaryAssignment = primaryAssignmentRow is null
            ? null
            : organizationalAssignments.First(x => x.id == primaryAssignmentRow.id);

        var baseLaborRoleIds = activePositionIds.Count == 0
            ? new List<long>()
            : await _db.PositionLaborRoles.AsNoTracking()
                .Where(x => !x.IsDeleted && activePositionIds.Contains(x.PositionId)
                            && (x.Status == "" || x.Status == "Active" || x.Status == "Activo"))
                .Select(x => x.LaborRoleId).Distinct().ToListAsync(cancellationToken);
        var contextualLaborRoleIds = activeUnitPositionIds.Count == 0
            ? new List<long>()
            : await _db.OrganizationUnitPositionLaborRoles.AsNoTracking()
                .Where(x => !x.IsDeleted && activeUnitPositionIds.Contains(x.OrganizationUnitPositionId)
                            && (x.Status == "" || x.Status == "Active" || x.Status == "Activo")
                            && (!x.ValidFrom.HasValue || x.ValidFrom <= now)
                            && (!x.ValidTo.HasValue || x.ValidTo >= now))
                .Select(x => x.LaborRoleId).Distinct().ToListAsync(cancellationToken);
        var derivedLaborRoleIds = baseLaborRoleIds.Concat(contextualLaborRoleIds).Distinct().ToList();
        var derivedLaborRoles = derivedLaborRoleIds.Count == 0
            ? new List<object>()
            : (await _db.LaborRoles.AsNoTracking().OperationallyEffective()
                .Where(x => derivedLaborRoleIds.Contains(x.Id))
                .OrderBy(x => x.Name)
                .Select(x => new
                {
                    id = x.PublicId,
                    laborRoleId = x.PublicId,
                    x.Name,
                    x.Code,
                    status = "Active",
                    source = baseLaborRoleIds.Contains(x.Id) && contextualLaborRoleIds.Contains(x.Id)
                        ? "Posición y contexto organizativo"
                        : baseLaborRoleIds.Contains(x.Id) ? "Posición" : "Unidad y posición",
                    validFrom = (DateTimeOffset?)null,
                    validTo = (DateTimeOffset?)null,
                    x.Criticality,
                    notes = string.Empty,
                    direct = false,
                    personOrganizationalAssignmentId = (Guid?)null
                })
                .ToListAsync(cancellationToken)).Cast<object>().ToList();

        var directLaborRoles = await (
            from assignment in _db.PersonAdditionalLaborRoleAssignments.AsNoTracking()
            join role in _db.LaborRoles.AsNoTracking().OperationallyEffective() on assignment.LaborRoleId equals role.Id
            join organizationalAssignment in _db.PersonOrganizationalAssignments.AsNoTracking()
                .OperationallyEffectiveAt(_db, now)
                on assignment.PersonOrganizationalAssignmentId equals organizationalAssignment.Id into organizationalAssignmentJoin
            from organizationalAssignment in organizationalAssignmentJoin.DefaultIfEmpty()
            where !assignment.IsDeleted && assignment.PersonId == person.Id
                  && (assignment.Status == "" || assignment.Status == "Active" || assignment.Status == "Activo")
                  && (!assignment.ValidFrom.HasValue || assignment.ValidFrom <= now)
                  && (!assignment.ValidTo.HasValue || assignment.ValidTo >= now)
                  && (!assignment.PersonOrganizationalAssignmentId.HasValue || organizationalAssignment != null)
            orderby role.Name
            select new
            {
                id = assignment.PublicId,
                laborRoleId = role.PublicId,
                role.Name,
                role.Code,
                assignment.Status,
                assignment.AssignmentSource,
                assignment.ValidFrom,
                assignment.ValidTo,
                role.Criticality,
                assignment.Notes,
                direct = true,
                personOrganizationalAssignmentId = organizationalAssignment == null
                    ? (Guid?)null
                    : organizationalAssignment.PublicId
            }).ToListAsync(cancellationToken);
        var laborRoles = directLaborRoles.Cast<object>().Concat(derivedLaborRoles).ToList();

        var accountRows = await (
            from account in _db.Accounts.AsNoTracking()
            join technicalPlatform in _db.TechnicalPlatforms.AsNoTracking() on account.TechnicalPlatformId equals technicalPlatform.Id into technicalPlatforms
            from technicalPlatform in technicalPlatforms.DefaultIfEmpty()
            where !account.IsDeleted && account.PersonId == person.Id
            orderby account.Username
            select new
            {
                id = account.PublicId,
                InternalId = account.Id,
                account.Username,
                account.Domain,
                account.AccountType,
                account.Status,
                account.IsPrivileged,
                IsTechnical = account.AccountType == "Technical" || account.AccountType == "Service",
                IsOrphan = !account.PersonId.HasValue,
                account.LastLoginAt,
                technicalPlatform = technicalPlatform != null ? technicalPlatform.Name : null
            })
            .Take(100).ToListAsync(cancellationToken);
        var accountIds = accountRows.Select(x => x.InternalId).ToArray();
        var applicationRows = await (
            from relation in _db.ApplicationConnectorAccountRecipients.AsNoTracking()
            join accountTechnicalConnection in _db.AccountTechnicalConnections.AsNoTracking() on relation.AccountTechnicalConnectionId equals accountTechnicalConnection.Id
            join applicationConnector in _db.BusinessApplicationConnectors.AsNoTracking() on relation.BusinessApplicationConnectorId equals applicationConnector.Id
            join application in _db.BusinessApplications.AsNoTracking() on applicationConnector.BusinessApplicationId equals application.Id
            where !relation.IsDeleted && !accountTechnicalConnection.IsDeleted && !applicationConnector.IsDeleted && !application.IsDeleted
                  && accountIds.Contains(accountTechnicalConnection.AccountId)
            select new { accountTechnicalConnection.AccountId, application.Name }).ToListAsync(cancellationToken);
        var applicationsByAccount = applicationRows
            .GroupBy(x => x.AccountId)
            .ToDictionary(x => x.Key, x => string.Join(", ", x.Select(item => item.Name).Distinct().OrderBy(name => name)));
        var accounts = accountRows.Select(x => new
        {
            x.id,
            x.Username,
            x.Domain,
            x.AccountType,
            x.Status,
            x.IsPrivileged,
            x.IsTechnical,
            x.IsOrphan,
            x.LastLoginAt,
            x.technicalPlatform,
            application = applicationsByAccount.GetValueOrDefault(x.InternalId)
        }).ToList();
        var technicalRoleRows = await (
            from assignment in _db.AccountTechnicalRoleAssignments.AsNoTracking()
            join role in _db.TechnicalRoles.AsNoTracking() on assignment.TechnicalRoleId equals role.Id
            join account in _db.Accounts.AsNoTracking() on assignment.AccountId equals account.Id
            where !assignment.IsDeleted
                  && assignment.ObservedState == TechnicalAccessAssignmentStates.Present
                  && !role.IsDeleted
                  && accountIds.Contains(assignment.AccountId)
            orderby role.Name
            select new { technicalRoleId = role.PublicId, InternalRoleId = role.Id, role.Name, role.Code, role.Criticality, Status = "Active", Source = assignment.SourceSummary, account = account.Username })
            .Take(200).ToListAsync(cancellationToken);
        var technicalRoles = technicalRoleRows.Select(x => new
        {
            x.technicalRoleId,
            x.Name,
            x.Code,
            x.Criticality,
            x.Status,
            x.Source,
            x.account
        }).ToList();
        var directPermissions = await (
            from assignment in _db.AccountTechnicalPermissionAssignments.AsNoTracking()
            join permission in _db.TechnicalPermissions.AsNoTracking() on assignment.TechnicalPermissionId equals permission.Id
            join account in _db.Accounts.AsNoTracking() on assignment.AccountId equals account.Id
            where !assignment.IsDeleted
                  && assignment.ObservedState == TechnicalAccessAssignmentStates.Present
                  && !permission.IsDeleted
                  && accountIds.Contains(assignment.AccountId)
            orderby permission.Name
            select new { technicalPermissionId = permission.PublicId, permission.Name, permission.Code, permission.Criticality, IsCritical = permission.Criticality == "Critical" || permission.Criticality == "Crítico" || permission.Criticality == "Critico", Status = "Active", Source = assignment.SourceSummary, account = account.Username })
            .Take(200).ToListAsync(cancellationToken);
        var roleIds = technicalRoleRows.Select(x => x.InternalRoleId).Distinct().ToArray();
        var inheritedPermissions = await (
            from technicalRolePermission in _db.TechnicalRolePermissions.AsNoTracking()
            join permission in _db.TechnicalPermissions.AsNoTracking() on technicalRolePermission.TechnicalPermissionId equals permission.Id
            where !permission.IsDeleted && roleIds.Contains(technicalRolePermission.TechnicalRoleId)
            orderby permission.Name
            select new { technicalPermissionId = permission.PublicId, permission.Name, permission.Code, permission.Criticality, IsCritical = permission.Criticality == "Critical" || permission.Criticality == "Crítico" || permission.Criticality == "Critico", Status = "Active", Source = "Heredado por rol", account = "Heredado por rol" })
            .Take(250).ToListAsync(cancellationToken);

        IReadOnlyList<IReadOnlyDictionary<string, object?>> personAgileRoleAssignments;
        string? optionalSectionWarning = null;
        try
        {
            personAgileRoleAssignments = await _operationalReadStore.GetPersonAgileRoleAssignmentsAsync(person.Id, person.EmployeeNumber, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            personAgileRoleAssignments = Array.Empty<IReadOnlyDictionary<string, object?>>();
            optionalSectionWarning = "No se pudo consultar la participación Agile. El resto del perfil continúa disponible.";
            _logger.LogWarning(exception, "No se pudo cargar la sección Agile de la identidad {PersonId}.", person.Id);
        }

        return UseCaseResponse.Ok(new
        {
            person = new
            {
                id = person.PublicId,
                rowVersion = person.RowVersion,
                person.EmployeeNumber,
                person.FirstName,
                person.LastName,
                displayName = string.IsNullOrWhiteSpace(person.FullName) ? person.EmployeeNumber : person.FullName,
                fullName = string.IsNullOrWhiteSpace(person.FullName) ? person.EmployeeNumber : person.FullName,
                personName = string.IsNullOrWhiteSpace(person.FullName) ? person.EmployeeNumber : person.FullName,
                name = string.IsNullOrWhiteSpace(person.FullName) ? person.EmployeeNumber : person.FullName,
                person.Email,
                status = person.EmploymentStatus,
                person.DocumentNumber,
                person.EmploymentType,
                person.EmploymentStatus,
                person.HireDate,
                person.TerminationDate,
                companyId = company?.id,
                costCenterId = costCenter?.id,
                person.Notes,
                company,
                organizationUnit = primaryAssignment is null ? null : new { id = primaryAssignment.organizationUnitId, code = primaryAssignment.organizationUnitCode, name = primaryAssignment.organizationUnitName, type = primaryAssignment.organizationUnitTypeName },
                costCenter,
            },
            organizationUnit = primaryAssignment,
            organizationalAssignments,
            position = primaryAssignment,
            laborRoles,
            primaryLaborRole = laborRoles.FirstOrDefault(),
            technicalRoles,
            permissions = directPermissions.Cast<object>().Concat(inheritedPermissions.Cast<object>()).ToList(),
            directPermissions,
            inheritedPermissions,
            tribes = personAgileRoleAssignments,
            accounts,
            warnings = optionalSectionWarning is null ? Array.Empty<string>() : new[] { optionalSectionWarning },
            totals = new { accounts = accounts.Count, positions = organizationalAssignments.Count, organizationalAssignments = organizationalAssignments.Count, laborRoles = laborRoles.Count, technicalRoles = technicalRoles.Count, permissions = directPermissions.Count + inheritedPermissions.Count, personAgileRoleAssignments = personAgileRoleAssignments.Count }
        });
    }

    public async Task<UseCaseResponse> UpdateAsync(
        Guid id,
        IReadOnlyDictionary<string, object?> values,
        CancellationToken cancellationToken = default,
        bool canManageLinkedUser = false
    )
    {
        var person = await ResolvePersonAsync(id, null, null, cancellationToken);
        if (person is null)
        {
            return UseCaseResponse.NotFound("No se encontró la identidad.");
        }
        var editable = await _db.Persons.FirstOrDefaultAsync(x => x.Id == person.Id && !x.IsDeleted, cancellationToken);
        if (editable is null)
        {
            return UseCaseResponse.NotFound("No se encontró la identidad.");
        }
        byte[] originalVersion;
        try { originalVersion = Convert.FromBase64String(Text(values, "rowVersion") ?? string.Empty); }
        catch (FormatException) { return UseCaseResponse.BadRequest("La versión de la Identidad no es válida."); }
        if (originalVersion.Length != 8)
            return UseCaseResponse.BadRequest("Debe indicar la versión leída de la Identidad.");

        if (HasInvalidGuid(values, "organizationUnitPositionId")
            || HasInvalidGuid(values, "personOrganizationalAssignmentId")
            || HasInvalidGuid(values, "laborRoleId")
            || HasInvalidGuid(values, "companyId")
            || HasInvalidGuid(values, "costCenterId"))
        {
            return UseCaseResponse.BadRequest("Uno de los identificadores públicos indicados no es válido.");
        }

        var organizationUnitPositionPublicId = GuidOrNull(values, "organizationUnitPositionId");
        long? organizationUnitPositionId = null;
        if (organizationUnitPositionPublicId.HasValue)
        {
            organizationUnitPositionId = await _db.OrganizationUnitPositions.AsNoTracking()
                .Where(x => x.PublicId == organizationUnitPositionPublicId.Value && !x.IsDeleted)
                .Select(x => (long?)x.Id)
                .FirstOrDefaultAsync(cancellationToken);
            if (!organizationUnitPositionId.HasValue)
            {
                return UseCaseResponse.BadRequest("La combinación de unidad y posición no existe.");
            }
        }

        if (GuidOrNull(values, "laborRoleId").HasValue)
        {
            return UseCaseResponse.Conflict("Los Roles Laborales adicionales se administran mediante el proceso gobernado de asignación y baja, no desde la edición general de la Identidad.");
        }

        var linkedAssignmentPublicId = GuidOrNull(values, "personOrganizationalAssignmentId");
        long? linkedAssignmentId = null;
        var now = DateTimeOffset.UtcNow;
        if (linkedAssignmentPublicId.HasValue)
        {
            linkedAssignmentId = await _db.PersonOrganizationalAssignments.AsNoTracking()
                .OperationallyEffectiveAt(_db, now)
                .Where(x => x.PublicId == linkedAssignmentPublicId.Value && x.PersonId == editable.Id)
                .Select(x => (long?)x.Id)
                .FirstOrDefaultAsync(cancellationToken);
            if (!linkedAssignmentId.HasValue)
            {
                return UseCaseResponse.BadRequest("La asignación organizativa indicada no pertenece a la identidad.");
            }
        }

        if (organizationUnitPositionId.HasValue)
        {
            var currentPrimaryPairId = await _db.PersonOrganizationalAssignments.AsNoTracking()
                .OperationallyEffectiveAt(_db, now)
                .Where(x => x.PersonId == editable.Id && x.IsPrimary)
                .Select(x => (long?)x.OrganizationUnitPositionId)
                .FirstOrDefaultAsync(cancellationToken);
            if (currentPrimaryPairId != organizationUnitPositionId)
            {
                return UseCaseResponse.Conflict("La asignación organizativa se modifica mediante la operación de movimiento, no desde la edición general de la identidad.");
            }
        }

        var hasCompany = HasKey(values, "companyId");
        var companyPublicId = GuidOrNull(values, "companyId");
        long? companyId = editable.CompanyId;
        if (hasCompany)
        {
            companyId = companyPublicId.HasValue
                ? await _db.Companies.AsNoTracking()
                    .Where(x => x.PublicId == companyPublicId.Value && !x.IsDeleted)
                    .Select(x => (long?)x.Id)
                    .FirstOrDefaultAsync(cancellationToken)
                : null;
            if (companyPublicId.HasValue && !companyId.HasValue)
            {
                return UseCaseResponse.BadRequest("La Empresa indicada no existe.");
            }
        }

        var hasCostCenter = HasKey(values, "costCenterId");
        var costCenterPublicId = GuidOrNull(values, "costCenterId");
        long? costCenterId = editable.CostCenterId;
        if (hasCostCenter)
        {
            costCenterId = costCenterPublicId.HasValue
                ? await _db.CostCenters.AsNoTracking()
                    .Where(x => x.PublicId == costCenterPublicId.Value && !x.IsDeleted)
                    .Select(x => (long?)x.Id)
                    .FirstOrDefaultAsync(cancellationToken)
                : null;
            if (costCenterPublicId.HasValue && !costCenterId.HasValue)
            {
                return UseCaseResponse.BadRequest("El Centro de Costo indicado no existe.");
            }
        }

        var updatedPerson = new Person
        {
            RowVersion = originalVersion,
            EmployeeNumber = editable.EmployeeNumber,
            FirstName = Text(values, "firstName") ?? editable.FirstName,
            LastName = Text(values, "lastName") ?? editable.LastName,
            Email = Text(values, "email") ?? editable.Email,
            DocumentNumber = editable.DocumentNumber,
            EmploymentType = Text(values, "employmentType") ?? editable.EmploymentType,
            EmploymentStatus = Text(values, "employmentStatus") ?? editable.EmploymentStatus,
            HireDate = editable.HireDate,
            TerminationDate = values.TryGetValue("terminationDate", out var suppliedDate) && suppliedDate is DateTimeOffset date
                ? date : editable.TerminationDate,
            CompanyId = companyId,
            CostCenterId = costCenterId,
            Notes = HasKey(values, "notes") ? Text(values, "notes") ?? string.Empty : editable.Notes
        };
        var requestedProperties = values.Keys.Where(key => key is not ("rowVersion" or "operationReason" or "organizationUnitPositionId"
            or "personOrganizationalAssignmentId" or "laborRoleId" or "linkedUserAction")).ToArray();
        var personUpdate = await _accessTasks.UpdatePersonByInternalIdAsync(editable.Id, updatedPerson, cancellationToken,
            requestedProperties, Text(values, "operationReason"), Text(values, "linkedUserAction"), canManageLinkedUser);
        if (personUpdate.Status != UseCaseHttpStatus.Ok)
        {
            return personUpdate;
        }

        return await GetAsync(editable.PublicId, null, null, cancellationToken);
    }

    private async Task<Person?> ResolvePersonAsync(
        Guid? id,
        string? email,
        string? employeeNumber,
        CancellationToken cancellationToken
    )
    {
        var query = _db.Persons.AsNoTracking().Where(x => !x.IsDeleted);
        if (id.HasValue)
        {
            var byGuid = await query.FirstOrDefaultAsync(x => x.PublicId == id.Value, cancellationToken);
            if (byGuid is not null)
            {
                return byGuid;
            }
        }
        var key = First(employeeNumber, email);
        if (!string.IsNullOrWhiteSpace(key))
        {
            return await query.FirstOrDefaultAsync(x => x.EmployeeNumber == key || x.Email == key || (x.FirstName + " " + x.LastName).Trim() == key, cancellationToken);
        }
        return null;
    }

    private static string? Text(
        IReadOnlyDictionary<string, object?> source,
        string key
    )
    {
        foreach (var pair in source)
        {
            if (!string.Equals(pair.Key, key, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            var value = pair.Value?.ToString();
            return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        }
        return null;
    }

    private static Guid? GuidOrNull(
        IReadOnlyDictionary<string, object?> source,
        string key
    )
    {
        return Guid.TryParse(Text(source, key), out var value) && value != Guid.Empty ? value : null;
    }

    private static bool HasKey(
        IReadOnlyDictionary<string, object?> source,
        string key
    )
    {
        return source.Keys.Any(candidate => string.Equals(candidate, key, StringComparison.OrdinalIgnoreCase));
    }

    private static bool HasInvalidGuid(
        IReadOnlyDictionary<string, object?> source,
        string key
    )
    {
        return HasKey(source, key)
           && Text(source, key) is { } value
           && (!Guid.TryParse(value, out var parsed) || parsed == Guid.Empty);
    }

    private static string? First(
        params string?[] values
    )
    {
        return values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
    }

    private static object EmptyProfile()
    {
        return new
    {
        person = new { },
        organizationUnit = new { },
        organizationalAssignments = Array.Empty<object>(),
        position = new { },
        laborRoles = Array.Empty<object>(),
        primaryLaborRole = new { },
        technicalRoles = Array.Empty<object>(),
        permissions = Array.Empty<object>(),
        directPermissions = Array.Empty<object>(),
        inheritedPermissions = Array.Empty<object>(),
        tribes = Array.Empty<object>(),
        accounts = Array.Empty<object>(),
        totals = new { accounts = 0, positions = 0, organizationalAssignments = 0, laborRoles = 0, technicalRoles = 0, permissions = 0, personAgileRoleAssignments = 0 }
    };
    }
}
