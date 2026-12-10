using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ReportService
{
    private const int TechnicalAccessListBatchSize = 100;

    private async Task<List<Dictionary<string, string>>> BuildTechnicalPlatformsListRowsAsync(
        IReadOnlyDictionary<string, string> filters,
        int limit,
        CancellationToken cancellationToken,
        long[]? selectedIds = null
    )
    {
        var requestedLimit = limit <= 0 ? int.MaxValue : limit;
        var search = OptionalReportFilter(filters, "search")?.Trim();
        var status = NormalizeTechnicalCatalogStatusFilter(filters);
        var sortBy = (OptionalReportFilter(filters, "sortBy") ?? "name").Trim().ToLowerInvariant();
        var desc = string.Equals(OptionalReportFilter(filters, "sortDir"), "desc", StringComparison.OrdinalIgnoreCase);

        var query = _db.TechnicalPlatforms.AsNoTracking().IgnoreQueryFilters()
            .Where(item => !item.IsDeleted);
        if (selectedIds is not null) query = query.Where(item => selectedIds.Contains(item.Id));

        if (!string.IsNullOrWhiteSpace(status))
        {
            query = query.Where(item => item.Status == status);
        }

        var platforms = await query
            .Select(item => new
            {
                item.Id,
                item.PublicId,
                item.Code,
                item.Name,
                item.Type,
                item.Description,
                item.Criticality,
                item.Status,
                item.TechnicalOwnerPersonId,
                item.FunctionalOwnerPersonId,
                item.SecurityOwnerPersonId
            })
            .ToListAsync(cancellationToken);

        var ownerIds = platforms
            .SelectMany(item => new[] { item.TechnicalOwnerPersonId, item.FunctionalOwnerPersonId, item.SecurityOwnerPersonId })
            .Where(id => id.HasValue)
            .Select(id => id!.Value)
            .Distinct()
            .ToArray();

        var ownersById = ownerIds.Length == 0
            ? new Dictionary<long, string>()
            : (await _db.Persons.AsNoTracking().IgnoreQueryFilters()
                .Where(person => ownerIds.Contains(person.Id))
                .Select(person => new { person.Id, person.FirstName, person.LastName, person.EmployeeNumber })
                .ToListAsync(cancellationToken))
                .ToDictionary(
                    person => person.Id,
                    person => FormatPlatformOwner($"{person.FirstName} {person.LastName}".Trim(), person.EmployeeNumber));

        var items = platforms
            .Select(item => new
            {
                item.Id,
                item.PublicId,
                item.Code,
                item.Name,
                TypeLabel = TechnicalPlatformTypeLabel(item.Type),
                item.Type,
                item.Description,
                item.Criticality,
                item.Status,
                TechnicalOwner = ResolvePlatformOwner(item.TechnicalOwnerPersonId, ownersById),
                FunctionalOwner = ResolvePlatformOwner(item.FunctionalOwnerPersonId, ownersById),
                SecurityOwner = ResolvePlatformOwner(item.SecurityOwnerPersonId, ownersById)
            })
            .Where(item => string.IsNullOrWhiteSpace(search)
                || ContainsInsensitive(item.Code, search)
                || ContainsInsensitive(item.Name, search)
                || ContainsInsensitive(item.Type, search)
                || ContainsInsensitive(item.TypeLabel, search)
                || ContainsInsensitive(item.Description, search))
            .ToList();

        items.Sort((left, right) =>
        {
            var primary = sortBy switch
            {
                "type" or "tipo" => CompareFormalOrgText(left.TypeLabel, right.TypeLabel, desc),
                "technicalownerpersonid" or "responsable_tecnico" => CompareFormalOrgText(left.TechnicalOwner, right.TechnicalOwner, desc),
                "functionalownerpersonid" or "responsable_funcional" => CompareFormalOrgText(left.FunctionalOwner, right.FunctionalOwner, desc),
                "securityownerpersonid" or "responsable_seguridad" => CompareFormalOrgText(left.SecurityOwner, right.SecurityOwner, desc),
                "criticality" or "criticidad" => CompareFormalOrgCriticality(left.Criticality, right.Criticality, desc),
                "status" or "estado" => CompareFormalOrgText(StatusLabel(left.Status), StatusLabel(right.Status), desc),
                "code" or "codigo" => CompareFormalOrgText(left.Code, right.Code, desc),
                _ => CompareFormalOrgText(left.Name, right.Name, desc)
            };
            if (primary != 0) return primary;
            var byName = CompareFormalOrgText(left.Name, right.Name, false);
            return byName != 0 ? byName : left.Id.CompareTo(right.Id);
        });

        var limited = items.Take(requestedLimit).ToList();
        var pendingByEntity = await LoadVisiblePendingOperationsAsync(
            nameof(TechnicalPlatform),
            limited.ToDictionary(item => item.Id, item => item.PublicId),
            cancellationToken);

        return limited.Select(item => new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["__sort_id"] = item.Id.ToString(CultureInfo.InvariantCulture),
            ["nombre"] = item.Name,
            ["codigo"] = item.Code,
            ["tipo"] = item.TypeLabel,
            ["responsable_tecnico"] = item.TechnicalOwner,
            ["responsable_funcional"] = item.FunctionalOwner,
            ["responsable_seguridad"] = item.SecurityOwner,
            ["criticidad"] = SeverityLabel(item.Criticality),
            ["tareas_pendientes"] = pendingByEntity.GetValueOrDefault(item.Id) ?? string.Empty,
            ["estado"] = StatusLabel(item.Status)
        }).ToList();
    }

    private async Task<List<Dictionary<string, string>>> BuildTechnicalAccessCatalogListRowsAsync(
        bool roles,
        IReadOnlyDictionary<string, string> filters,
        int limit,
        CancellationToken cancellationToken,
        long[]? selectedIds = null
    )
    {
        var catalog = new TechnicalAccessCatalogService(_db);
        var requestedLimit = limit <= 0 ? int.MaxValue : limit;
        var search = OptionalReportFilter(filters, "search")?.Trim();
        var status = NormalizeTechnicalCatalogStatusFilter(filters);
        var sortBy = OptionalReportFilter(filters, "sortBy")?.Trim();
        var sortDir = string.Equals(OptionalReportFilter(filters, "sortDir"), "desc", StringComparison.OrdinalIgnoreCase)
            ? "desc"
            : "asc";

        Guid? applicationId = Guid.TryParse(OptionalReportFilter(filters, "businessApplicationId"), out var parsedAppId)
            ? parsedAppId
            : null;
        Guid? connectorId = Guid.TryParse(OptionalReportFilter(filters, "connectorId"), out var parsedConnId)
            ? parsedConnId
            : null;

        var page = 1;
        var rows = new List<Dictionary<string, string>>();
        while (rows.Count < requestedLimit)
        {
            var result = selectedIds is not null
                ? await catalog.SearchReportWindowAsync(roles, selectedIds, search, applicationId, connectorId, cancellationToken,
                    string.IsNullOrWhiteSpace(sortBy) ? "name" : sortBy, sortDir, status)
                : await catalog.SearchTableAsync(
                roles,
                search,
                applicationId,
                connectorId,
                page,
                TechnicalAccessListBatchSize,
                cancellationToken,
                includeInactive: true,
                sortBy: string.IsNullOrWhiteSpace(sortBy) ? "name" : sortBy,
                sortDir: sortDir,
                status: status);

            if (result.Items.Count == 0)
            {
                break;
            }

            foreach (var item in result.Items)
            {
                var access = item.Access;
                rows.Add(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["__sort_id"] = access.Id.ToString(),
                    ["__order_id"] = access.InternalId.ToString(CultureInfo.InvariantCulture),
                    ["__sort_platform"] = access.TechnicalPlatformName ?? string.Empty,
                    ["__sort_platform_null"] = access.TechnicalPlatformName is null ? "1" : "0",
                    ["__sort_application"] = access.ApplicationName ?? string.Empty,
                    ["__sort_application_null"] = access.ApplicationName is null ? "1" : "0",
                    ["__sort_connector"] = access.ConnectorName ?? string.Empty,
                    ["__sort_connector_null"] = access.ConnectorName is null ? "1" : "0",
                    ["__sort_status"] = access.Status.Equals("Active", StringComparison.OrdinalIgnoreCase) || access.Status.Equals("Activo", StringComparison.OrdinalIgnoreCase) || access.Status.Length == 0 ? "Activo"
                        : access.Status.Equals("Inactive", StringComparison.OrdinalIgnoreCase) || access.Status.Equals("Inactivo", StringComparison.OrdinalIgnoreCase) ? "Inactivo"
                        : access.Status.Equals("Pending", StringComparison.OrdinalIgnoreCase) ? "Pendiente" : access.Status,
                    ["__sort_criticality"] = access.Criticality.ToUpperInvariant() switch { "HIGH" => "Alta", "LOW" => "Baja", "CRITICAL" => "Crítica", "NONE" => "Ninguna", _ => "Media" },
                    ["__sort_governance"] = GovernedOperationPresentation.Label(item.PendingOperations.FirstOrDefault()),
                    ["nombre"] = access.Name,
                    ["codigo"] = access.Code,
                    ["plataforma_tecnica"] = string.IsNullOrWhiteSpace(access.TechnicalPlatformName) ? "—" : access.TechnicalPlatformName,
                    ["aplicacion"] = string.IsNullOrWhiteSpace(access.ApplicationName) ? "—" : access.ApplicationName,
                    ["conector"] = string.IsNullOrWhiteSpace(access.ConnectorName) ? "—" : access.ConnectorName,
                    ["criticidad"] = SeverityLabel(access.Criticality),
                    ["tareas_pendientes"] = FormatAgilePendingOperations(item.PendingOperations, item.GovernedOperations),
                    ["estado"] = StatusLabel(access.Status)
                });

                if (rows.Count >= requestedLimit)
                {
                    break;
                }
            }

            if (page * TechnicalAccessListBatchSize >= result.Total)
            {
                break;
            }
            page++;
        }

        return rows;
    }

    private async Task<List<Dictionary<string, string>>> BuildAccountsListRowsAsync(
        IReadOnlyDictionary<string, string> filters,
        int limit,
        CancellationToken cancellationToken,
        long[]? selectedIds = null
    )
    {
        var requestedLimit = limit <= 0 ? int.MaxValue : limit;
        var search = OptionalReportFilter(filters, "search")?.Trim();
        var status = NormalizeTechnicalCatalogStatusFilter(filters);
        var sortBy = (OptionalReportFilter(filters, "sortBy") ?? "username").Trim().ToLowerInvariant();
        var desc = string.Equals(OptionalReportFilter(filters, "sortDir"), "desc", StringComparison.OrdinalIgnoreCase);

        Guid? platformPublicId = Guid.TryParse(OptionalReportFilter(filters, "technicalPlatformId"), out var parsedPlatform)
            ? parsedPlatform
            : null;
        Guid? personPublicId = Guid.TryParse(OptionalReportFilter(filters, "personId"), out var parsedPerson)
            ? parsedPerson
            : null;

        var query = _db.Accounts.AsNoTracking().IgnoreQueryFilters()
            .Where(item => !item.IsDeleted);
        if (selectedIds is not null) query = query.Where(item => selectedIds.Contains(item.Id));

        if (!string.IsNullOrWhiteSpace(status))
        {
            query = query.Where(item => item.Status == status);
        }

        if (platformPublicId.HasValue)
        {
            var platformInternalId = await _db.TechnicalPlatforms.AsNoTracking().IgnoreQueryFilters()
                .Where(p => p.PublicId == platformPublicId.Value)
                .Select(p => (long?)p.Id)
                .SingleOrDefaultAsync(cancellationToken);
            if (!platformInternalId.HasValue)
            {
                return [];
            }
            query = query.Where(item => item.TechnicalPlatformId == platformInternalId.Value);
        }

        if (personPublicId.HasValue)
        {
            var personInternalId = await _db.Persons.AsNoTracking().IgnoreQueryFilters()
                .Where(p => p.PublicId == personPublicId.Value)
                .Select(p => (long?)p.Id)
                .SingleOrDefaultAsync(cancellationToken);
            if (!personInternalId.HasValue)
            {
                return [];
            }
            query = query.Where(item => item.PersonId == personInternalId.Value);
        }

        var accounts = await query
            .Select(item => new
            {
                item.Id,
                item.PublicId,
                item.Username,
                item.Domain,
                item.AccountType,
                item.Status,
                item.IsPrivileged,
                item.TechnicalPlatformId,
                item.PersonId
            })
            .ToListAsync(cancellationToken);

        var platformIds = accounts.Select(item => item.TechnicalPlatformId).Distinct().ToArray();
        var platformsById = platformIds.Length == 0
            ? new Dictionary<long, (string Name, string Code)>()
            : (await _db.TechnicalPlatforms.AsNoTracking().IgnoreQueryFilters()
                .Where(p => platformIds.Contains(p.Id))
                .Select(p => new { p.Id, p.Name, p.Code })
                .ToListAsync(cancellationToken))
                .ToDictionary(p => p.Id, p => (p.Name, p.Code));

        var personIds = accounts.Where(item => item.PersonId.HasValue).Select(item => item.PersonId!.Value).Distinct().ToArray();
        var personsById = personIds.Length == 0
            ? new Dictionary<long, (string FullName, string EmployeeNumber)>()
            : (await _db.Persons.AsNoTracking().IgnoreQueryFilters()
                .Where(p => personIds.Contains(p.Id))
                .Select(p => new { p.Id, p.FirstName, p.LastName, p.EmployeeNumber })
                .ToListAsync(cancellationToken))
                .ToDictionary(p => p.Id, p => (FullName: $"{p.FirstName} {p.LastName}".Trim(), EmployeeNumber: p.EmployeeNumber));

        var items = accounts
            .Select(item =>
            {
                var platform = platformsById.GetValueOrDefault(item.TechnicalPlatformId);
                (string FullName, string EmployeeNumber) personInfo = default;
                var hasPerson = item.PersonId.HasValue && personsById.TryGetValue(item.PersonId.Value, out personInfo);
                var personName = item.PersonId.HasValue
                    ? (hasPerson && !string.IsNullOrWhiteSpace(personInfo.FullName) ? personInfo.FullName : "Sin dato")
                    : "Sin asociar";
                var employeeNumber = hasPerson ? personInfo.EmployeeNumber : string.Empty;
                return new
                {
                    item.Id,
                    item.PublicId,
                    item.Username,
                    EmployeeNumber = employeeNumber,
                    PlatformName = string.IsNullOrWhiteSpace(platform.Name) ? "Sin plataforma" : platform.Name,
                    PlatformCode = platform.Code ?? string.Empty,
                    AccountTypeLabel = TechnicalAccountTypeLabel(item.AccountType),
                    Domain = string.IsNullOrWhiteSpace(item.Domain) ? "Sin dominio" : item.Domain!,
                    PersonName = personName,
                    item.IsPrivileged,
                    Classification = item.IsPrivileged ? "Privilegiada" : "Estándar",
                    StatusLabel = TechnicalAccountStatusLabel(item.Status)
                };
            })
            .Where(item => string.IsNullOrWhiteSpace(search)
                || ContainsInsensitive(item.Username, search)
                || ContainsInsensitive(item.Domain, search)
                || ContainsInsensitive(item.PersonName, search)
                || ContainsInsensitive(item.EmployeeNumber, search)
                || ContainsInsensitive(item.PlatformName, search)
                || ContainsInsensitive(item.PlatformCode, search))
            .ToList();

        items.Sort((left, right) =>
        {
            var primary = sortBy switch
            {
                "technicalplatform" or "plataforma_tecnica" => CompareFormalOrgText(left.PlatformName, right.PlatformName, desc),
                "accounttype" or "tipo" => CompareFormalOrgText(left.AccountTypeLabel, right.AccountTypeLabel, desc),
                "domain" or "dominio" => CompareFormalOrgText(left.Domain, right.Domain, desc),
                "person" or "persona" => CompareFormalOrgText(left.PersonName, right.PersonName, desc),
                "isprivileged" or "clasificacion" => (desc ? -1 : 1) * left.IsPrivileged.CompareTo(right.IsPrivileged),
                "status" or "estado" => CompareFormalOrgText(left.StatusLabel, right.StatusLabel, desc),
                _ => CompareFormalOrgText(left.Username, right.Username, desc)
            };
            if (primary != 0) return primary;
            var byUser = CompareFormalOrgText(left.Username, right.Username, false);
            return byUser != 0 ? byUser : left.Id.CompareTo(right.Id);
        });

        var limited = items.Take(requestedLimit).ToList();
        var pendingByEntity = await LoadVisiblePendingOperationsAsync(
            nameof(Account),
            limited.ToDictionary(item => item.Id, item => item.PublicId),
            cancellationToken);

        return limited.Select(item => new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["__sort_id"] = item.Id.ToString(CultureInfo.InvariantCulture),
            ["cuenta"] = item.Username,
            ["legajo"] = string.IsNullOrWhiteSpace(item.EmployeeNumber) ? "—" : item.EmployeeNumber,
            ["plataforma_tecnica"] = item.PlatformName,
            ["tipo"] = item.AccountTypeLabel,
            ["dominio"] = item.Domain,
            ["persona"] = item.PersonName,
            ["clasificacion"] = item.Classification,
            ["tareas_pendientes"] = pendingByEntity.GetValueOrDefault(item.Id) ?? string.Empty,
            ["estado"] = item.StatusLabel
        }).ToList();
    }

    private async Task<List<Dictionary<string, string>>> BuildTechnicalConnectionsListRowsAsync(
        IReadOnlyDictionary<string, string> filters,
        int limit,
        CancellationToken cancellationToken,
        long[]? selectedIds = null
    )
    {
        var requestedLimit = limit <= 0 ? int.MaxValue : limit;
        var search = OptionalReportFilter(filters, "search")?.Trim();
        var status = NormalizeTechnicalCatalogStatusFilter(filters);
        var sortBy = (OptionalReportFilter(filters, "sortBy") ?? "name").Trim().ToLowerInvariant();
        var desc = string.Equals(OptionalReportFilter(filters, "sortDir"), "desc", StringComparison.OrdinalIgnoreCase);

        var query = _db.TechnicalConnections.AsNoTracking().IgnoreQueryFilters()
            .Where(item => !item.IsDeleted);
        if (selectedIds is not null) query = query.Where(item => selectedIds.Contains(item.Id));

        if (!string.IsNullOrWhiteSpace(status))
        {
            query = query.Where(item => item.Status == status);
        }

        var connections = await query
            .Select(item => new
            {
                item.Id,
                item.PublicId,
                item.Code,
                item.Name,
                item.Type,
                item.Description,
                item.Status,
                item.TechnicalPlatformId
            })
            .ToListAsync(cancellationToken);

        var platformIds = connections.Select(item => item.TechnicalPlatformId).Distinct().ToArray();
        var platformsById = platformIds.Length == 0
            ? new Dictionary<long, string>()
            : await _db.TechnicalPlatforms.AsNoTracking().IgnoreQueryFilters()
                .Where(p => platformIds.Contains(p.Id))
                .ToDictionaryAsync(p => p.Id, p => p.Name, cancellationToken);

        var connectionIds = connections.Select(item => item.Id).ToArray();
        var connectorCounts = connectionIds.Length == 0
            ? new Dictionary<long, int>()
            : await _db.Connectors.AsNoTracking().IgnoreQueryFilters()
                .Where(c => !c.IsDeleted && connectionIds.Contains(c.TechnicalConnectionId))
                .GroupBy(c => c.TechnicalConnectionId)
                .Select(group => new { ConnectionId = group.Key, Count = group.Count() })
                .ToDictionaryAsync(x => x.ConnectionId, x => x.Count, cancellationToken);

        var items = connections
            .Select(item => new
            {
                item.Id,
                item.PublicId,
                item.Code,
                item.Name,
                item.Description,
                TypeLabel = TechnicalConnectorTypeLabel(item.Type),
                PlatformName = platformsById.GetValueOrDefault(item.TechnicalPlatformId) ?? "Plataforma no disponible",
                ConnectorCount = connectorCounts.GetValueOrDefault(item.Id, 0),
                item.Status
            })
            .Where(item => string.IsNullOrWhiteSpace(search)
                || ContainsInsensitive(item.Code, search)
                || ContainsInsensitive(item.Name, search)
                || ContainsInsensitive(item.Description, search))
            .ToList();

        items.Sort((left, right) =>
        {
            var primary = sortBy switch
            {
                "type" or "tipo" => CompareFormalOrgText(left.TypeLabel, right.TypeLabel, desc),
                "platform" or "plataforma_tecnica" => CompareFormalOrgText(left.PlatformName, right.PlatformName, desc),
                "connectorcount" or "cantidad_conectores" => (desc ? -1 : 1) * left.ConnectorCount.CompareTo(right.ConnectorCount),
                "status" or "estado" => CompareFormalOrgText(StatusLabel(left.Status), StatusLabel(right.Status), desc),
                "code" or "codigo" => CompareFormalOrgText(left.Code, right.Code, desc),
                _ => CompareFormalOrgText(left.Name, right.Name, desc)
            };
            if (primary != 0) return primary;
            var byName = CompareFormalOrgText(left.Name, right.Name, false);
            return byName != 0 ? byName : left.Id.CompareTo(right.Id);
        });

        var limited = items.Take(requestedLimit).ToList();
        var pendingByEntity = await LoadVisiblePendingOperationsAsync(
            nameof(TechnicalConnection),
            limited.ToDictionary(item => item.Id, item => item.PublicId),
            cancellationToken);

        return limited.Select(item => new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["__sort_id"] = item.Id.ToString(CultureInfo.InvariantCulture),
            ["nombre"] = item.Name,
            ["codigo"] = item.Code,
            ["tipo"] = item.TypeLabel,
            ["plataforma_tecnica"] = item.PlatformName,
            ["cantidad_conectores"] = item.ConnectorCount.ToString(CultureInfo.InvariantCulture),
            ["tareas_pendientes"] = pendingByEntity.GetValueOrDefault(item.Id) ?? string.Empty,
            ["estado"] = StatusLabel(item.Status)
        }).ToList();
    }

    private async Task<List<Dictionary<string, string>>> BuildConnectorsListRowsAsync(
        IReadOnlyDictionary<string, string> filters,
        int limit,
        CancellationToken cancellationToken,
        long[]? selectedIds = null
    )
    {
        var requestedLimit = limit <= 0 ? int.MaxValue : limit;
        var search = OptionalReportFilter(filters, "search")?.Trim();
        var status = NormalizeTechnicalCatalogStatusFilter(filters);
        var sortBy = (OptionalReportFilter(filters, "sortBy") ?? "name").Trim().ToLowerInvariant();
        var desc = string.Equals(OptionalReportFilter(filters, "sortDir"), "desc", StringComparison.OrdinalIgnoreCase);

        var query = _db.Connectors.AsNoTracking().IgnoreQueryFilters()
            .Where(item => !item.IsDeleted);
        if (selectedIds is not null) query = query.Where(item => selectedIds.Contains(item.Id));

        if (!string.IsNullOrWhiteSpace(status))
        {
            query = query.Where(item => item.Status == status);
        }

        var connectors = await query
            .Select(item => new
            {
                item.Id,
                item.PublicId,
                item.Code,
                item.Name,
                item.Description,
                item.Status,
                item.TechnicalConnectionId,
                item.OperationalConfigurationJson
            })
            .ToListAsync(cancellationToken);

        var connectionIds = connectors.Select(item => item.TechnicalConnectionId).Distinct().ToArray();
        var connectionsById = connectionIds.Length == 0
            ? new Dictionary<long, (string Name, string Code, string Type, long PlatformId)>()
            : (await _db.TechnicalConnections.AsNoTracking().IgnoreQueryFilters()
                .Where(c => connectionIds.Contains(c.Id))
                .Select(c => new { c.Id, c.Name, c.Code, c.Type, c.TechnicalPlatformId })
                .ToListAsync(cancellationToken))
                .ToDictionary(c => c.Id, c => (c.Name, c.Code, c.Type, PlatformId: c.TechnicalPlatformId));

        var platformIds = connectionsById.Values.Select(c => c.PlatformId).Distinct().ToArray();
        var platformsById = platformIds.Length == 0
            ? new Dictionary<long, string>()
            : await _db.TechnicalPlatforms.AsNoTracking().IgnoreQueryFilters()
                .Where(p => platformIds.Contains(p.Id))
                .ToDictionaryAsync(p => p.Id, p => p.Name, cancellationToken);

        var items = connectors
            .Select(item =>
            {
                var hasConnection = connectionsById.TryGetValue(item.TechnicalConnectionId, out var conn);
                var connectionLabel = hasConnection
                    ? (!string.IsNullOrWhiteSpace(conn.Name) ? conn.Name : conn.Code)
                    : "Conexión técnica no disponible";
                var platformName = hasConnection
                    ? platformsById.GetValueOrDefault(conn.PlatformId) ?? "Plataforma no disponible"
                    : "Plataforma no disponible";
                var typeLabel = hasConnection ? TechnicalConnectorTypeLabel(conn.Type) : "—";
                return new
                {
                    item.Id,
                    item.PublicId,
                    item.Code,
                    item.Name,
                    item.Description,
                    TypeLabel = typeLabel,
                    PlatformName = platformName,
                    ConnectionName = connectionLabel,
                    EnvironmentLabel = ConnectorEnvironmentLabel(item.OperationalConfigurationJson),
                    item.Status
                };
            })
            .Where(item => string.IsNullOrWhiteSpace(search)
                || ContainsInsensitive(item.Code, search)
                || ContainsInsensitive(item.Name, search)
                || ContainsInsensitive(item.Description, search))
            .ToList();

        items.Sort((left, right) =>
        {
            var primary = sortBy switch
            {
                "type" or "tipo" => CompareFormalOrgText(left.TypeLabel, right.TypeLabel, desc),
                "platform" or "plataforma_tecnica" => CompareFormalOrgText(left.PlatformName, right.PlatformName, desc),
                "connection" or "conexion" => CompareFormalOrgText(left.ConnectionName, right.ConnectionName, desc),
                "environment" or "ambiente" => CompareFormalOrgText(left.EnvironmentLabel, right.EnvironmentLabel, desc),
                "status" or "estado" => CompareFormalOrgText(StatusLabel(left.Status), StatusLabel(right.Status), desc),
                "code" or "codigo" => CompareFormalOrgText(left.Code, right.Code, desc),
                _ => CompareFormalOrgText(left.Name, right.Name, desc)
            };
            if (primary != 0) return primary;
            var byName = CompareFormalOrgText(left.Name, right.Name, false);
            return byName != 0 ? byName : left.Id.CompareTo(right.Id);
        });

        var limited = items.Take(requestedLimit).ToList();
        var pendingByEntity = await LoadVisiblePendingOperationsAsync(
            nameof(Connector),
            limited.ToDictionary(item => item.Id, item => item.PublicId),
            cancellationToken);

        return limited.Select(item => new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["__sort_id"] = item.Id.ToString(CultureInfo.InvariantCulture),
            ["nombre"] = item.Name,
            ["codigo"] = item.Code,
            ["tipo"] = item.TypeLabel,
            ["plataforma_tecnica"] = item.PlatformName,
            ["conexion"] = item.ConnectionName,
            ["ambiente"] = item.EnvironmentLabel,
            ["tareas_pendientes"] = pendingByEntity.GetValueOrDefault(item.Id) ?? string.Empty,
            ["estado"] = StatusLabel(item.Status)
        }).ToList();
    }

    private static string? NormalizeTechnicalCatalogStatusFilter(IReadOnlyDictionary<string, string> filters)
    {
        var raw = OptionalReportFilter(filters, "status")
            ?? OptionalReportFilter(filters, "statusFilter")
            ?? OptionalReportFilter(filters, "estado")
            ?? string.Empty;
        if (string.IsNullOrWhiteSpace(raw) || raw.Equals("all", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return raw.Trim().ToLowerInvariant() switch
        {
            "active" or "activo" => "Active",
            "inactive" or "inactivo" => "Inactive",
            "disabled" or "deshabilitado" => "Disabled",
            "blocked" or "bloqueado" => "Blocked",
            _ => raw.Trim()
        };
    }

    private static string FormatPlatformOwner(string fullName, string? employeeNumber)
    {
        var parts = new[] { fullName.Trim(), (employeeNumber ?? string.Empty).Trim() }
            .Where(part => !string.IsNullOrWhiteSpace(part))
            .ToArray();
        return parts.Length > 0 ? string.Join(" · ", parts) : "Responsable no disponible";
    }

    private static string ResolvePlatformOwner(long? ownerId, IReadOnlyDictionary<long, string> ownersById)
    {
        if (!ownerId.HasValue)
        {
            return "Sin responsable";
        }

        return ownersById.TryGetValue(ownerId.Value, out var label)
            ? label
            : "Responsable no disponible";
    }

    private static string TechnicalPlatformTypeLabel(string? type) => (type ?? string.Empty).Trim() switch
    {
        "Directory" => "Directorio",
        "Database" => "Base de datos",
        "CoreBanking" => "Core bancario",
        "Legacy" => "Sistema legado",
        "Application" => "Aplicación",
        "Infrastructure" => "Infraestructura",
        var raw when !string.IsNullOrWhiteSpace(raw) => raw,
        _ => "—"
    };

    private static string TechnicalAccountTypeLabel(string? type) => (type ?? string.Empty).Trim() switch
    {
        "Named" => "Personal",
        "Technical" => "Técnica",
        "Service" => "Servicio",
        "Privileged" => "Privilegiada",
        "Shared" => "Compartida",
        var raw when !string.IsNullOrWhiteSpace(raw) => raw,
        _ => "Sin dato"
    };

    private static string TechnicalAccountStatusLabel(string? status) => (status ?? string.Empty).Trim() switch
    {
        "Active" => "Activo",
        "Inactive" => "Inactivo",
        "Disabled" => "Deshabilitado",
        "Blocked" => "Bloqueado",
        var raw when !string.IsNullOrWhiteSpace(raw) => StatusLabel(raw),
        _ => "Sin dato"
    };

    private static string TechnicalConnectorTypeLabel(string? type) => (type ?? string.Empty).Trim() switch
    {
        "ActiveDirectoryLdap" => "Active Directory / LDAP",
        "SqlServer" => "SQL Server",
        "OracleDatabase" => "Oracle Database",
        "PostgreSql" => "PostgreSQL",
        "MySql" => "MySQL",
        "Db2" => "IBM DB2",
        "GenericOdbc" => "ODBC genérico",
        "GenericDatabase" => "Base de datos genérica",
        "PowerShell" => "PowerShell",
        "CommandLine" => "Línea de comandos",
        "SapRoles" => "SAP Roles",
        "SapHr" => "SAP HR",
        "SapHana" => "SAP HANA",
        "SapSuccessFactors" => "SAP SuccessFactors",
        "AS400Adapter" => "AS/400",
        "TestData" => "Datos de prueba",
        var raw when !string.IsNullOrWhiteSpace(raw) => raw,
        _ => "—"
    };

    private static string ConnectorEnvironmentLabel(string? configurationJson)
    {
        if (!string.IsNullOrWhiteSpace(configurationJson))
        {
            try
            {
                using var doc = JsonDocument.Parse(configurationJson);
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    foreach (var prop in doc.RootElement.EnumerateObject())
                    {
                        if (prop.Name.Equals("mode", StringComparison.OrdinalIgnoreCase)
                            || prop.Name.Equals("environment", StringComparison.OrdinalIgnoreCase))
                        {
                            var value = prop.Value.GetString() ?? string.Empty;
                            if (value.Contains("qa", StringComparison.OrdinalIgnoreCase))
                            {
                                return "Validación / QA";
                            }
                        }
                    }
                }
            }
            catch (JsonException)
            {
            }
        }

        return "Producción";
    }
}
