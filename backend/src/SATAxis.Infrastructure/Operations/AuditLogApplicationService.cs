using System.Data;
using System.Text.Json;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Matrices;
using SATAxis.Application.Operations;
using SATAxis.Application.Persistence;
using SATAxis.Infrastructure.Querying;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public sealed class AuditLogApplicationService : IAuditLogApplicationService
{
    private readonly IApplicationDataSession _data;
    public AuditLogApplicationService(IApplicationDataSession data)
    {
        _data = data;
    }

    public async Task<AuditChangePresentation?> ReadChangesAsync(long id, CancellationToken cancellationToken = default)
    {
        var logs = await AvailableProductQueries.Audit(_data.Query<AuditLog>().AsNoTracking()).Where(item => item.Id == id).Take(1).ToListAsync(cancellationToken);
        var log = logs.SingleOrDefault();
        return log is null ? null : AuditChangeFormatter.Format(log).Presentation;
    }

    public IReadOnlyDictionary<long, AuditChangeSummary> ReadChangeSummaries(IReadOnlyList<AuditLog> logs)
    {
        var summaries = new Dictionary<long, AuditChangeSummary>();
        foreach (var log in logs)
        {
            var summary = AuditChangeSummaryFormatter.From(log);
            if (summary is not null) summaries[log.Id] = summary;
        }
        return summaries;
    }

    public async Task<IReadOnlySet<long>> ReadPersonCreationReservationIdsAsync(
        IReadOnlyList<AuditLog> logs, CancellationToken cancellationToken = default)
    {
        var candidates = logs.Where(log => log.TargetEntityType == nameof(Person)
            && log.Action == ExecutionOperationTypes.Create && log.Result == "Success"
            && log.TargetEntityPublicId.HasValue && !string.IsNullOrWhiteSpace(log.CorrelationId)).ToArray();
        if (candidates.Length == 0) return new HashSet<long>();

        var people = candidates.Select(log => log.TargetEntityPublicId!.Value).Distinct().ToArray();
        var correlations = candidates.Select(log => log.CorrelationId).Distinct().ToArray();
        var requests = await _data.Query<AuditLog>().AsNoTracking()
            .Where(log => log.TargetEntityType == nameof(Person) && log.Action == "RequestPersonCreation"
                && log.Result == "Success" && log.TargetEntityPublicId.HasValue
                && people.Contains(log.TargetEntityPublicId.Value) && correlations.Contains(log.CorrelationId))
            .Select(log => new { PersonId = log.TargetEntityPublicId!.Value, log.CorrelationId })
            .ToListAsync(cancellationToken);
        var linked = requests.Select(log => (log.PersonId, log.CorrelationId)).ToHashSet();
        return candidates.Where(log => linked.Contains((log.TargetEntityPublicId!.Value, log.CorrelationId)))
            .Select(log => log.Id).ToHashSet();
    }

    public async Task<PagedResult<AuditLog>> SearchAsync(
        AuditLogSearchRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var page = request.Page <= 0 ? 1 : request.Page;
        var pageSize = request.PageSize is <= 0 or > 500 ? 50 : request.PageSize;
        var query = ApplyFilters(_data.Query<AuditLog>(), request.IncludeTechnical, request.Search, request.Category, request.Result, request.Module, request.Severity, request.CorrelationId, request.From, request.To);
        var total = await query.CountAsync(cancellationToken);
        page = Math.Min(page, Math.Max(1, (int)Math.Ceiling(total / (double)pageSize)));
        var items = await ApplyOrdering(query, request.SortBy, request.SortDir).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken);
        return new PagedResult<AuditLog>(items, total, page, pageSize);
    }

    public async Task<IReadOnlyList<AuditLog>> ExportAsync(
        bool includeTechnical,
        int limit = 5000,
        CancellationToken cancellationToken = default,
        AuditLogSearchRequest? request = null
    )
    {
        var query = ApplyFilters(_data.Query<AuditLog>(), includeTechnical, request?.Search, request?.Category,
            request?.Result, request?.Module, request?.Severity, request?.CorrelationId, request?.From, request?.To);
        return await ApplyOrdering(query, request?.SortBy, request?.SortDir)
            .Take(Math.Clamp(limit, 1, 50_000)).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyDictionary<long, AuditReasonPresentation>> ReadReasonPresentationsAsync(
        IReadOnlyList<AuditLog> logs, CancellationToken cancellationToken = default)
    {
        var contexts = logs.Select(log => (log.Id, Context: OperationReasonContextStorage.Read(log.OperationReasonContextJson)))
            .Where(item => item.Context is not null).ToArray();
        var userIds = contexts.SelectMany(item => new[] { item.Context!.InitiatorUserId, item.Context.AuthorUserId })
            .Where(id => id.HasValue).Select(id => id!.Value).Distinct().ToArray();
        var users = new Dictionary<Guid, ReportUserIdentity>();
        if (userIds.Length > 0)
        {
            var userRows = await ReportUserPresentation.ReadAsync(_data, publicIds: userIds, ct: cancellationToken);
            foreach (var user in userRows) users.Add(user.Id, user);
        }

        string? Actor(string kind, Guid? id) => kind switch
        {
            "System" => "SATAxis",
            "Human" when id.HasValue && users.TryGetValue(id.Value, out var user) =>
                ReportUserPresentation.Format(user.Username, user.PersonName),
            "Human" when id.HasValue => "Usuario no disponible",
            "Human" => "Usuario no identificado",
            _ => null
        };

        return contexts.ToDictionary(item => item.Id, item => new AuditReasonPresentation(
            item.Context!.Origin,
            Actor(item.Context.InitiatorKind, item.Context.InitiatorUserId),
            Actor(item.Context.AuthorKind, item.Context.AuthorUserId),
            item.Context.OriginTaskId));
    }

    private static IOrderedQueryable<AuditLog> ApplyOrdering(IQueryable<AuditLog> query, string? sortBy, string? sortDir)
    {
        var descending = string.Equals(sortDir, "desc", StringComparison.OrdinalIgnoreCase);
        return sortBy?.ToLowerInvariant() switch
        {
            "category" => AuditLogDisplayOrdering.Apply(query, nameof(AuditLog.Category), descending),
            "action" => AuditLogDisplayOrdering.Apply(query, nameof(AuditLog.Action), descending),
            "targetentitytype" => AuditLogDisplayOrdering.Apply(query, nameof(AuditLog.TargetEntityType), descending),
            "result" => AuditLogDisplayOrdering.Apply(query, nameof(AuditLog.Result), descending),
            "severity" => AuditLogDisplayOrdering.Apply(query, nameof(AuditLog.Severity), descending),
            "timestamp" => descending
                ? query.OrderByDescending(x => x.Timestamp).ThenBy(x => x.Id)
                : query.OrderBy(x => x.Timestamp).ThenBy(x => x.Id),
            "username" => descending
                ? query.OrderByDescending(x => x.Username == "" || x.Username == "anonymous" ? "No autenticado" : x.Username).ThenBy(x => x.Id)
                : query.OrderBy(x => x.Username == "" || x.Username == "anonymous" ? "No autenticado" : x.Username).ThenBy(x => x.Id),
            "eventcode" => descending
                ? query.OrderBy(x => x.EventCode == "").ThenByDescending(x => x.EventCode).ThenBy(x => x.Id)
                : query.OrderBy(x => x.EventCode == "").ThenBy(x => x.EventCode).ThenBy(x => x.Id),
            "correlationid" => descending
                ? query.OrderBy(x => x.CorrelationId == "").ThenByDescending(x => x.CorrelationId).ThenBy(x => x.Id)
                : query.OrderBy(x => x.CorrelationId == "").ThenBy(x => x.CorrelationId).ThenBy(x => x.Id),
            "ipaddress" => descending
                ? query.OrderBy(x => x.IpAddress == null || x.IpAddress.Trim() == "").ThenByDescending(x => x.IpAddress.Trim()).ThenBy(x => x.Id)
                : query.OrderBy(x => x.IpAddress == null || x.IpAddress.Trim() == "").ThenBy(x => x.IpAddress.Trim()).ThenBy(x => x.Id),
            _ => query.OrderByDescending(x => x.Timestamp).ThenByDescending(x => x.Id)
        };
    }

    private IQueryable<AuditLog> ApplyFilters(
        IQueryable<AuditLog> query,
        bool includeTechnical,
        string? search,
        string? category,
        string? result,
        string? module,
        string? severity,
        string? correlationId,
        DateTimeOffset? from,
        DateTimeOffset? to
    )
    {
        query = ApplyBusinessVisibility(query, includeTechnical);
        if (!string.IsNullOrWhiteSpace(search))
        {
            query = SqlServerTextSearch.WhereContains(query, search, SqlServerTextSearch.UsesSqlServer(_data),
                x => x.Action,
                x => x.Username,
                x => x.TargetEntityType,
                x => x.Message,
                x => x.EventCode);
        }
        if (!string.IsNullOrWhiteSpace(category))
        {
            query = query.Where(x => x.Category == category);
        }
        if (!string.IsNullOrWhiteSpace(result))
        {
            query = query.Where(x => x.Result == result);
        }
        if (!string.IsNullOrWhiteSpace(module))
        {
            query = query.Where(x => x.Module == module);
        }
        if (!string.IsNullOrWhiteSpace(severity))
        {
            query = query.Where(x => x.Severity == severity);
        }
        if (!string.IsNullOrWhiteSpace(correlationId))
        {
            query = query.Where(x => x.CorrelationId == correlationId);
        }
        if (from.HasValue)
        {
            query = query.Where(x => x.Timestamp >= from.Value);
        }
        if (to.HasValue)
        {
            query = query.Where(x => x.Timestamp <= to.Value);
        }
        return query;
    }

    internal static IQueryable<AuditLog> ApplyBusinessVisibility(IQueryable<AuditLog> query, bool includeTechnical)
    {
        query = AvailableProductQueries.Audit(query);
        if (includeTechnical) return query;

        // Los eventos técnicos exitosos de bajo valor se ocultan, pero un error
        // nunca debe desaparecer: es evidencia operativa y debe poder abrirse.
        return query.Where(x =>
            x.Result == "Failed" || x.Result == "Warning" ||
            x.Severity == "C" || x.Severity == "E" || x.Severity == "S" ||
            x.ErrorCode != "" ||
            (x.TargetEntityType != "HttpRequest" && x.TargetEntityType != "Solicitud HTTP" &&
             !x.Action.StartsWith("Http") && x.Action != "Solicitud enviada" &&
             x.Action != "Consulta de información" && !x.Message.StartsWith("Solicitud GET") &&
             !x.Message.StartsWith("Solicitud POST") && !x.RequestPath.StartsWith("/api/auth/me")));
    }
}
