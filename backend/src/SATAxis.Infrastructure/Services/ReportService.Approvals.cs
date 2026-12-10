using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ReportService
{
    private static readonly IReadOnlyDictionary<string, string> ApprovalResourceTypeLabels = BuildApprovalResourceTypeLabels();
    private sealed record ApprovalReportVote(long Id, long ApprovalWorkflowId, int Level, long SysUserId, Guid? ObligationId,
        string Username, Guid? UserPublicId, string UserDisplayName, string UserEmail,
        string Decision, string Comment, DateTimeOffset DecidedAt);
    private sealed record ApprovalReportFlow(ApprovalWorkflow Workflow, ApprovalReportSnapshot? Snapshot,
        IReadOnlyList<ApprovalReportVote> Votes)
    {
        internal IReadOnlyDictionary<Guid, ApprovalReportActor> Assignees { get; } =
            (Snapshot?.Assignees ?? []).ToDictionary(x => x.Id);
    }
    private sealed record ApprovalReportCycle(Guid Id, IReadOnlyList<ApprovalReportFlow> Flows,
        string Outcome, DateTimeOffset RequestedAt, DateTimeOffset StartedAt, DateTimeOffset? ResolvedAt);
    private sealed record ApprovalQueueState(Guid PublicId, string Status, DateTimeOffset? StartedAt,
        DateTimeOffset? FinishedAt, string Error, long? ParentId);
    private sealed record ApprovalAccessState(Guid PublicId, string Status, DateTimeOffset? ExecutedAt,
        DateTimeOffset? VerifiedAt, string Evidence, string Error);

    private async Task<List<Dictionary<string, string>>> BuildApprovalRowsAsync(
        IReadOnlyDictionary<string, string> filters, DateTimeOffset? dateFrom, DateTimeOffset? dateTo,
        int limit, CancellationToken ct, Guid[]? selectedCycles = null)
    {
        var (mode, basis) = ApprovalReportOptions(filters);
        var workflows = AvailableProductQueries.Approvals(_db.ApprovalWorkflows.IgnoreQueryFilters().AsNoTracking(), _db);
        if (selectedCycles is not null) workflows = workflows.Where(workflow => selectedCycles.Contains(workflow.ReportCycleId));
        var requesterPublicId = TryGuidFilter(filters, "requester_public_id");
        var deciderPublicId = TryGuidFilter(filters, "decider_public_id");
        var personPublicId = TryGuidFilter(filters, "person_public_id");
        var accountPublicId = TryGuidFilter(filters, "account_public_id");
        var applicationPublicId = TryGuidFilter(filters, "application_public_id");
        var platformPublicId = TryGuidFilter(filters, "technical_platform_public_id");
        var connectorPublicId = TryGuidFilter(filters, "connector_public_id");
        if (requesterPublicId.HasValue || deciderPublicId.HasValue || personPublicId.HasValue
            || accountPublicId.HasValue || applicationPublicId.HasValue || platformPublicId.HasValue
            || connectorPublicId.HasValue)
        {
            const string entityFilterSql = """
SELECT DISTINCT w.ReportCycleId
FROM sataxis.ApprovalWorkflow w
LEFT JOIN sataxis.SysUser requester ON requester.Id=w.RequesterSysUserId
WHERE (@requesterPublicId IS NULL OR requester.PublicId=TRY_CONVERT(uniqueidentifier,@requesterPublicId))
  AND (@windowCycles IS NULL OR w.ReportCycleId IN (SELECT TRY_CONVERT(uniqueidentifier,[value]) FROM OPENJSON(@windowCycles)))
  AND (@deciderPublicId IS NULL OR EXISTS (
      SELECT 1 FROM sataxis.ApprovalWorkflowDecision d
      INNER JOIN sataxis.SysUser decidingUser ON decidingUser.Id=d.SysUserId
      WHERE d.ApprovalWorkflowId=w.Id AND decidingUser.PublicId=TRY_CONVERT(uniqueidentifier,@deciderPublicId)))
  AND (@personPublicId IS NULL OR TRY_CONVERT(uniqueidentifier,JSON_VALUE(w.ReportSnapshotJson,N'$.targets.person.id'))=TRY_CONVERT(uniqueidentifier,@personPublicId))
  AND (@accountPublicId IS NULL OR TRY_CONVERT(uniqueidentifier,JSON_VALUE(w.ReportSnapshotJson,N'$.targets.account.id'))=TRY_CONVERT(uniqueidentifier,@accountPublicId))
  AND (@applicationPublicId IS NULL OR TRY_CONVERT(uniqueidentifier,JSON_VALUE(w.ReportSnapshotJson,N'$.targets.application.id'))=TRY_CONVERT(uniqueidentifier,@applicationPublicId))
  AND (@platformPublicId IS NULL OR TRY_CONVERT(uniqueidentifier,JSON_VALUE(w.ReportSnapshotJson,N'$.targets.platform.id'))=TRY_CONVERT(uniqueidentifier,@platformPublicId))
  AND (@connectorPublicId IS NULL OR TRY_CONVERT(uniqueidentifier,JSON_VALUE(w.ReportSnapshotJson,N'$.targets.connector.id'))=TRY_CONVERT(uniqueidentifier,@connectorPublicId));
""";
            var matchingRows = await AgileRawSqlStore.QueryAsync(_db, entityFilterSql, ct,
                new Dictionary<string, object?>
                {
                    ["@windowCycles"] = selectedCycles is null ? null : JsonSerializer.Serialize(selectedCycles),
                    ["@requesterPublicId"] = requesterPublicId?.ToString(),
                    ["@deciderPublicId"] = deciderPublicId?.ToString(),
                    ["@personPublicId"] = personPublicId?.ToString(),
                    ["@accountPublicId"] = accountPublicId?.ToString(),
                    ["@applicationPublicId"] = applicationPublicId?.ToString(),
                    ["@platformPublicId"] = platformPublicId?.ToString(),
                    ["@connectorPublicId"] = connectorPublicId?.ToString()
                });
            var matchingCycles = matchingRows.Select(row => Convert.ToString(row.GetValueOrDefault("ReportCycleId")))
                .Where(value => Guid.TryParse(value, out _)).Select(value => Guid.Parse(value!)).Distinct().ToArray();
            workflows = workflows.Where(x => matchingCycles.Contains(x.ReportCycleId));
        }
        // Acotar candidatos sin cortar las otras políticas ni los votos del mismo ciclo.
        // La fecha original de solicitud está congelada en el contexto; se filtra después de leerlo.
        if ((dateFrom.HasValue || dateTo.HasValue) && basis != "solicitud")
        {
            IQueryable<Guid> candidates;
            if (basis == "ciclo")
                candidates = workflows.Where(x => (!dateFrom.HasValue || x.CreatedAt >= dateFrom.Value)
                    && (!dateTo.HasValue || x.CreatedAt <= dateTo.Value)).Select(x => x.ReportCycleId);
            else
            candidates = from workflow in workflows
                    join vote in _db.ApprovalWorkflowDecisions.IgnoreQueryFilters().AsNoTracking()
                        on workflow.Id equals vote.ApprovalWorkflowId
                    where (!dateFrom.HasValue || vote.DecidedAt >= dateFrom.Value)
                        && (!dateTo.HasValue || vote.DecidedAt <= dateTo.Value)
                    select workflow.ReportCycleId;
            if (basis == "resolucion")
                candidates = candidates.Union(workflows.Where(x => x.ResolvedAt.HasValue && x.ResolutionJson != null
                    && (!dateFrom.HasValue || x.ResolvedAt >= dateFrom.Value) && (!dateTo.HasValue || x.ResolvedAt <= dateTo.Value))
                    .Select(x => x.ReportCycleId));
            workflows = workflows.Where(x => candidates.Contains(x.ReportCycleId));
        }
        var definitions = await workflows.OrderBy(x => x.Id).ToListAsync(ct);
        if (definitions.Count == 0) return [];
        var ids = definitions.Select(x => x.Id).ToArray();
        // Proyectar explícitamente el contrato histórico evita exigir columnas de captura
        // incorporadas después de la instalación. La identidad visible se resuelve contra
        // SysUser y los votos conservan sus campos inmutables originales.
        var votes = (await (
                from vote in _db.ApprovalWorkflowDecisions.IgnoreQueryFilters().AsNoTracking()
                where ids.Contains(vote.ApprovalWorkflowId)
                join user in _db.SysUsers.IgnoreQueryFilters().AsNoTracking()
                    on vote.SysUserId equals user.Id into users
                from user in users.DefaultIfEmpty()
                select new ApprovalReportVote(vote.Id, vote.ApprovalWorkflowId, vote.Level, vote.SysUserId, vote.ObligationId,
                    vote.Username, vote.UserPublicId ?? (user == null ? null : user.PublicId),
                    vote.UserPublicId.HasValue || vote.UserDisplayName != string.Empty ? vote.UserDisplayName
                        : user != null && user.Person != null ? (user.Person.FirstName + " " + user.Person.LastName).Trim() : string.Empty,
                    vote.UserEmail != string.Empty ? vote.UserEmail : user == null ? string.Empty : user.Email,
                    vote.Decision, vote.Comment, vote.DecidedAt))
            .ToListAsync(ct)).ToLookup(x => x.ApprovalWorkflowId);
        var cycles = definitions.Select(x => new ApprovalReportFlow(x, ReadApprovalSnapshot(x),
                votes[x.Id].OrderBy(v => v.Level).ToList()))
            .GroupBy(x => x.Workflow.ReportCycleId).Select(BuildApprovalCycle)
            .Where(x => x is not null).Select(x => x!)
            .Where(x => basis == "decision"
                ? x.Flows.SelectMany(f => f.Votes).Any(v => ApprovalDateInRange(v.DecidedAt, dateFrom, dateTo))
                : ApprovalDateInRange(basis == "solicitud" ? x.RequestedAt : basis == "ciclo" ? x.StartedAt : x.ResolvedAt, dateFrom, dateTo))
            .OrderByDescending(x => x.ResolvedAt).ThenBy(x => x.Flows[0].Workflow.Id).ToList();
        if (cycles.Count == 0) return [];

        // Sólo metadatos de ejecución. Nunca traer PayloadJson ni resultados masivos de certificación.
        var modelIds = cycles.SelectMany(x => x.Flows).Where(x => x.Workflow.SourceType == "Model")
            .Select(x => x.Workflow.SourceId).Distinct().ToArray();
        var accessIds = cycles.SelectMany(x => x.Flows).Where(x => x.Workflow.SourceType == "Access")
            .Select(x => x.Workflow.SourceId).Distinct().ToArray();
        var queue = modelIds.Length == 0 ? new Dictionary<Guid, ApprovalQueueState>()
            : await _db.ExecutionQueueItems.IgnoreQueryFilters().AsNoTracking().Where(x => modelIds.Contains(x.PublicId))
                .Select(x => new ApprovalQueueState(x.PublicId, x.Status, x.StartedAt, x.FinishedAt,
                    x.ErrorMessage, x.ParentExecutionQueueItemId)).ToDictionaryAsync(x => x.PublicId, ct);
        var requestIds = cycles.SelectMany(x => x.Flows).Where(x => x.Workflow.SourceType == ModelChangeApprovalGate.RequestSource)
            .Select(x => x.Workflow.SourceId).Distinct().ToArray();
        if (requestIds.Length > 0)
        {
            var requests = await _db.ModelChangeRequests.AsNoTracking().Where(x => requestIds.Contains(x.PublicId))
                .Select(x => new { x.PublicId, x.Status, x.AppliedAt, LastAttempt = _db.ModelChangeAttempts
                    .Where(a => a.ModelChangeRequestId == x.Id).OrderByDescending(a => a.Number)
                    .Select(a => new { a.StartedAt, a.FinishedAt, a.FailureCode }).FirstOrDefault() }).ToListAsync(ct);
            foreach (var request in requests)
                queue.Add(request.PublicId, new(request.PublicId, request.Status, request.LastAttempt?.StartedAt,
                    request.AppliedAt ?? request.LastAttempt?.FinishedAt,
                    request.LastAttempt?.FailureCode is null ? "" : "Falló la aplicación del cambio.", null));
        }
        var access = accessIds.Length == 0 ? new Dictionary<Guid, ApprovalAccessState>()
            : await _db.AccessRemediationTasks.IgnoreQueryFilters().AsNoTracking().Where(x => accessIds.Contains(x.PublicId))
                .Select(x => new ApprovalAccessState(x.PublicId, x.Status, x.ExecutedAt, x.VerifiedAt,
                    x.EvidenceReference, x.ErrorMessage)).ToDictionaryAsync(x => x.PublicId, ct);
        var parentIds = queue.Values.Where(x => x.ParentId.HasValue).Select(x => x.ParentId!.Value).Distinct().ToArray();
        var parents = parentIds.Length == 0 ? new Dictionary<long, Guid>()
            : await _db.ExecutionQueueItems.IgnoreQueryFilters().AsNoTracking().Where(x => parentIds.Contains(x.Id))
                .Select(x => new { x.Id, x.PublicId }).ToDictionaryAsync(x => x.Id, x => x.PublicId, ct);
        var legacyAssigneeIds = cycles.SelectMany(x => x.Flows).SelectMany(flow => flow.Workflow.Levels
            .Where(level => level.UserId.HasValue && !flow.Assignees.ContainsKey(level.UserId.Value))
            .Select(level => level.UserId!.Value)).Distinct().ToArray();
        var legacyAssignees = (await ReportUserPresentation.ReadAsync(_db, publicIds: legacyAssigneeIds, ct: ct))
            .ToDictionary(x => x.Id);
        var rows = new List<Dictionary<string, string>>();
        long windowCharacters = 0;
        void AddRow(Dictionary<string, string> value)
        {
            if (selectedCycles is not null)
            {
                var characters = value.Values.Sum(text => (long)(text?.Length ?? 0));
                windowCharacters += characters + 256;
                if (characters > 4_194_304 || windowCharacters > 8_388_608)
                    throw new InvalidOperationException("El detalle de Aprobaciones supera la capacidad de lectura por ventana.");
            }
            rows.Add(value);
        }
        foreach (var cycle in cycles)
        {
            ct.ThrowIfCancellationRequested();
            foreach (var flow in mode == "decisiones" ? cycle.Flows : cycle.Flows.Take(1))
            {
                var row = ApprovalBaseRow(cycle, flow, mode, queue.GetValueOrDefault(flow.Workflow.SourceId),
                    access.GetValueOrDefault(flow.Workflow.SourceId), parents, legacyAssignees);
                if (mode == "decisiones")
                {
                    foreach (var entry in ApprovalReportObligations(flow))
                    {
                        var vote = entry.Vote;
                        if (basis == "decision" && !ApprovalDateInRange(vote?.DecidedAt, dateFrom, dateTo)) continue;
                        var detail = new Dictionary<string, string>(row, StringComparer.OrdinalIgnoreCase);
                        AddApprovalDecision(detail, flow, entry.Definition, vote, entry.Level, cycle.Outcome,
                            legacyAssignees);
                        if (entry.ObligationId is Guid obligationId) detail["__sort_id"] += ":" + obligationId.ToString("N");
                        AddRow(detail);
                    }
                }
                else AddRow(row);
            }
        }
        var rowFilters = filters.Where(x => !x.Key.Equals("detalle", StringComparison.OrdinalIgnoreCase)
                && !x.Key.Equals("criterio_fecha", StringComparison.OrdinalIgnoreCase)
                && !x.Key.Equals("requester_public_id", StringComparison.OrdinalIgnoreCase)
                && !x.Key.Equals("decider_public_id", StringComparison.OrdinalIgnoreCase)
                && !x.Key.Equals("person_public_id", StringComparison.OrdinalIgnoreCase)
                && !x.Key.Equals("account_public_id", StringComparison.OrdinalIgnoreCase)
                && !x.Key.Equals("application_public_id", StringComparison.OrdinalIgnoreCase)
                && !x.Key.Equals("technical_platform_public_id", StringComparison.OrdinalIgnoreCase)
                && !x.Key.Equals("connector_public_id", StringComparison.OrdinalIgnoreCase))
            .ToDictionary(x => x.Key, x => x.Value, StringComparer.OrdinalIgnoreCase);
        rowFilters.Remove("tipo_recurso", out var requestedResourceType);
        if (!string.IsNullOrWhiteSpace(requestedResourceType))
        {
            if (!ApprovalResourceTypeLabels.ContainsKey(requestedResourceType.Trim()))
                throw new ArgumentException("El tipo de recurso solicitado no pertenece al catálogo de operaciones gobernadas.");
            rows = rows.Where(row => row.GetValueOrDefault("__tipo_recurso", string.Empty)
                .Equals(requestedResourceType.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
        }
        // En la vista de solicitudes el filtro de voto selecciona ciclos que contienen
        // ese voto; se conserva la cadena completa, igual que con el período de decisión.
        if (rowFilters.Remove("decision", out var requestedDecision) && !string.IsNullOrWhiteSpace(requestedDecision))
        {
            if (mode == "solicitudes")
            {
                var matching = cycles.Where(x => x.Flows.Any(f => ApprovalReportObligations(f)
                    .Select(entry => ApprovalDecisionLabel(f, entry.Vote, entry.Level, x.Outcome))
                    .Any(label => MatchesApprovalDecision(label, requestedDecision))))
                    .Select(x => x.Id.ToString()).ToHashSet(StringComparer.OrdinalIgnoreCase);
                rows = rows.Where(x => matching.Contains(x["ciclo"])).ToList();
            }
            else rows = rows.Where(x => MatchesApprovalDecision(x["decision"], requestedDecision)).ToList();
        }
        var orderingFilters = filters.ContainsKey("sortBy")
            ? filters
            : new Dictionary<string, string>(filters, StringComparer.OrdinalIgnoreCase)
            {
                ["sortBy"] = "fecha_solicitud",
                ["sortDir"] = "desc"
            };
        return ReportRowOrdering.Apply(ApplyReportFilters(rows, rowFilters, "APPROVAL_HISTORY"), orderingFilters, limit, "APPROVAL_HISTORY");
    }

    private static (string Mode, string DateBasis) ApprovalReportOptions(IReadOnlyDictionary<string, string> filters)
    {
        var mode = ApprovalReportOption(filters, "detalle", "decisiones", ["decisiones", "solicitudes"]);
        var basis = ApprovalReportOption(filters, "criterio_fecha", "solicitud", ["solicitud", "ciclo", "resolucion", "decision"]);
        if (filters.Any(x => !string.IsNullOrWhiteSpace(x.Value)
            && (x.Key.Equals("contexto_afectado", StringComparison.OrdinalIgnoreCase)
                || x.Key.Equals("column_contexto_afectado", StringComparison.OrdinalIgnoreCase)
                || x.Key.Equals("field_contexto_afectado", StringComparison.OrdinalIgnoreCase))))
            throw new ArgumentException("La columna Contexto afectado no admite filtros. Use los filtros de Identidad, Cuenta, Aplicación, Plataforma o Conector.");
        return (mode, basis);
    }

    private static string ApprovalReportOption(IReadOnlyDictionary<string, string> filters, string key,
        string fallback, string[] allowed)
    {
        var value = filters.GetValueOrDefault(key, fallback).Trim().ToLowerInvariant();
        if (value.Length == 0) value = fallback;
        if (!allowed.Contains(value)) throw new ArgumentException($"La opción '{key}' del reporte de aprobaciones no es válida.");
        return value;
    }

    private static ApprovalReportSnapshot? ReadApprovalSnapshot(ApprovalWorkflow workflow)
    {
        try
        {
            var snapshot = JsonSerializer.Deserialize<ApprovalReportSnapshot>(workflow.ReportSnapshotJson, CertificationReportJsonOptions);
            if (snapshot is null || snapshot.Version == 0) return null;
            if (snapshot.Version != 1 || snapshot.Context is null || snapshot.Context.Changes is null)
                throw new InvalidOperationException("El contexto histórico de aprobación tiene un formato no compatible.");
            return snapshot;
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException($"No se pudo leer el contexto histórico del flujo de aprobación {workflow.PublicId}.", ex);
        }
    }

    private static ApprovalReportCycle? BuildApprovalCycle(IGrouping<Guid, ApprovalReportFlow> group)
    {
        var flows = group.OrderBy(x => x.Workflow.Id).ToList();
        var votes = flows.SelectMany(x => x.Votes).ToList();
        var rejected = votes.Where(x => x.Decision == "Rejected").OrderBy(x => x.DecidedAt).FirstOrDefault();
        // El estado mutable puede ser Superseded. La evidencia de los votos conserva el resultado.
        var approved = flows.All(x => x.Workflow.Resolution is { } resolution
            ? resolution.HasAllRequiredVotes(x.Votes.Where(vote => vote.Decision == "Approved" && vote.ObligationId.HasValue)
                .Select(vote => (vote.Level, vote.ObligationId!.Value)))
            : x.Workflow.Levels.Count > 0 && Enumerable.Range(1, x.Workflow.Levels.Count)
                .All(level => x.Votes.Any(v => v.Level == level && v.Decision == "Approved")));
        var pending = flows.Any(x => x.Workflow.IsCurrent && !x.Workflow.IsDeleted && x.Workflow.Status == "Pending");
        var blocked = flows.Any(x => x.Workflow.IsCurrent && x.Workflow.Resolution?.BlockReason is not null);
        var superseded = flows.Any(x => !x.Workflow.IsCurrent && x.Workflow.Resolution is not null);
        if (rejected is null && !approved && !pending && !blocked && !superseded) return null;
        return new(group.Key, flows, rejected is not null ? "Rechazada" : blocked ? "Aprobación bloqueada"
            : approved ? "Aprobada" : pending ? "Pendiente" : "Sustituida",
            flows.Min(x => x.Snapshot?.RequestedAt ?? x.Workflow.CreatedAt), flows.Min(x => x.Workflow.CreatedAt),
            rejected?.DecidedAt ?? (approved && !blocked ? votes.Max(x => x.DecidedAt) : superseded ? flows.Max(x => x.Workflow.ResolvedAt) : null));
    }

    private static bool ApprovalDateInRange(DateTimeOffset? value, DateTimeOffset? from, DateTimeOffset? to) =>
        !from.HasValue && !to.HasValue || value.HasValue && (!from.HasValue || value >= from) && (!to.HasValue || value <= to);

    private Dictionary<string, string> ApprovalBaseRow(ApprovalReportCycle cycle, ApprovalReportFlow flow,
        string mode, ApprovalQueueState? queue, ApprovalAccessState? access, IReadOnlyDictionary<long, Guid> parents,
        IReadOnlyDictionary<Guid, ReportUserIdentity> legacyAssignees)
    {
        var workflow = flow.Workflow;
        var snapshot = flow.Snapshot;
        var context = snapshot?.Context;
        var requesterUsername = FirstText(snapshot?.Requester?.Username, context?.RequestedBy, "Sin solicitante identificado");
        var requester = ReportUserPresentation.Format(requesterUsername, snapshot?.Requester?.Name);
        var resourceCode = FirstText(ApprovalResourceCode(workflow, snapshot));
        var historicalResource = context?.Resource;
        // En flujos de modelo sin un recurso congelado, el título puede traer el estado de la solicitud.
        if (workflow.SourceType is ("Model" or ModelChangeApprovalGate.RequestSource) && historicalResource is not null && historicalResource == workflow.Title
            && context?.Operation is { Length: > 0 } operation)
        {
            var prefix = $"{operation} · Pendiente de aprobación · ";
            if (historicalResource.StartsWith(prefix, StringComparison.Ordinal))
                historicalResource = historicalResource[prefix.Length..];
        }
        var resourceLabel = workflow.ResourceType.Equals(nameof(Person), StringComparison.OrdinalIgnoreCase)
            ? FirstText(snapshot?.Targets?.Person?.Name, ApprovalResourceLabel(historicalResource, resourceCode))
            : ApprovalResourceLabel(historicalResource, resourceCode);
        var allVotes = cycle.Flows.SelectMany(x => x.Votes).OrderBy(x => x.DecidedAt).ThenBy(x => x.Id).ToList();
        var policiesByFlow = cycle.Flows.ToDictionary(x => x.Workflow.Id,
            x => FirstText(x.Snapshot?.PolicyName, "Política sin nombre conservado"));
        var resolvedLevels = mode == "decisiones" ? ResolvedApprovalLevels(flow) : cycle.Flows.Sum(ResolvedApprovalLevels);
        IReadOnlyList<ApprovalReportFlow> countedFlows = mode == "decisiones" ? [flow] : cycle.Flows;
        var requiredDecisions = countedFlows.Select(x => x.Workflow.Resolution is { } resolution
            ? resolution.RequiredDecisions : x.Workflow.Levels.Count).ToArray();
        var responsibilityLabels = cycle.Flows.SelectMany(x => x.Workflow.Resolution?.Obligations ?? [])
            .ToDictionary(x => x.Id, x => x.Label);
        var row = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["__sort_id"] = workflow.Id.ToString("D20", CultureInfo.InvariantCulture),
            ["solicitud"] = workflow.SourceId.ToString(), ["ciclo"] = cycle.Id.ToString(), ["flujo"] = workflow.PublicId.ToString(),
            ["tipo_solicitud"] = workflow.SourceType is "Model" or ModelChangeApprovalGate.RequestSource ? "Cambio de modelo" : workflow.SourceType == "Access" ? "Cambio de acceso" : "Solicitud gobernada",
            ["fecha_solicitud"] = FormatDate(cycle.RequestedAt), ["inicio_ciclo"] = FormatDate(cycle.StartedAt), ["fecha_resolucion"] = FormatDate(cycle.ResolvedAt),
            ["solicitante"] = requester,
            ["nombre_solicitante"] = FirstText(snapshot?.Requester?.Name), ["email_solicitante"] = FirstText(snapshot?.Requester?.Email), ["solicitante_id"] = FirstText(snapshot?.Requester?.Id.ToString()),
            ["origen"] = FirstText(snapshot?.Origin), ["accion"] = FirstText(context?.Operation), ["accion_politica"] = FirstText(snapshot?.FlowOperation, workflow.OperationType),
            ["__tipo_recurso"] = workflow.ResourceType, ["tipo_recurso"] = ApprovalResourceTypeLabel(workflow.ResourceType),
            ["recurso_id"] = FirstText(workflow.ResourceId?.ToString()), ["recurso"] = resourceLabel,
            ["codigo_recurso"] = resourceCode,
            ["justificacion"] = FirstText(context?.RequestReason), ["observaciones"] = FirstText(context?.Observations), ["efecto_solicitado"] = FirstText(context?.RequestedEffect),
            ["politica"] = mode == "decisiones" ? FirstText(snapshot?.PolicyName, "Política sin nombre conservado")
                : ApprovalJoin(cycle.Flows.Select(x => FirstText(x.Snapshot?.PolicyName, "Política sin nombre conservado"))),
            ["codigo_politica"] = mode == "decisiones" ? FirstText(snapshot?.PolicyCode)
                : ApprovalJoin(cycle.Flows.Select(x => x.Snapshot?.PolicyCode)),
            ["resultado_solicitud"] = cycle.Outcome, ["resultado"] = cycle.Outcome,
            ["vigencia_flujo"] = workflow.IsCurrent ? "Vigente" : "Sustituido", ["estado_flujo"] = ApprovalWorkflowStatus(workflow.Status),
            ["niveles_requeridos"] = (mode == "decisiones" ? workflow.Levels.Count : cycle.Flows.Sum(x => x.Workflow.Levels.Count)).ToString(CultureInfo.InvariantCulture),
            ["niveles_resueltos"] = resolvedLevels.ToString(CultureInfo.InvariantCulture),
            ["decisiones_requeridas"] = requiredDecisions.Any(count => count is null) ? "—"
                : requiredDecisions.Sum().GetValueOrDefault().ToString(CultureInfo.InvariantCulture),
            ["decisiones_aprobadas"] = countedFlows.Sum(x => x.Votes.Count(vote => vote.Decision == "Approved")).ToString(CultureInfo.InvariantCulture),
            ["causa_bloqueo"] = FirstText(string.Join('\n', countedFlows.Select(x => x.Workflow.Resolution?.BlockReason).OfType<string>().Distinct())),
            ["autoaprobacion_permitida"] = workflow.AllowRequesterSelfApproval ? "Sí" : "No",
            ["decisiones"] = string.Join('\n', allVotes.Select(v =>
                $"{policiesByFlow[v.ApprovalWorkflowId]} · Nivel {v.Level} · "
                + (v.ObligationId is Guid obligationId && responsibilityLabels.TryGetValue(obligationId, out var label)
                    ? $"{label} · " : string.Empty)
                + $"{v.Username} · {ApprovalVoteLabel(v.Decision)} · {FormatDate(v.DecidedAt)} · {FirstText(v.Comment)}")),
            ["estado_ejecucion"] = queue is not null ? ApprovalExecutionStatus(queue.Status) : access is not null ? TranslateRemediationStatus(access.Status) : "Sin ejecución vinculada",
            ["inicio_ejecucion"] = FormatDate(queue?.StartedAt), ["fin_ejecucion"] = FormatDate(queue?.FinishedAt ?? access?.ExecutedAt),
            ["fecha_verificacion"] = FormatDate(access?.VerifiedAt), ["evidencia"] = FirstText(access?.Evidence), ["error"] = FirstText(queue?.Error, access?.Error),
            ["solicitud_padre"] = queue?.ParentId is { } parent && parents.TryGetValue(parent, out var parentPublicId) ? parentPublicId.ToString() : "—",
            ["correlacion_tecnica"] = FirstText(snapshot?.CorrelationId), ["propuesta"] = FirstText(workflow.ProposalHash),
            ["decisor"] = FirstText(ReportUserPresentation.Join(allVotes.Select(x =>
                ReportUserPresentation.Format(x.Username, x.UserDisplayName)))), ["decisor_id"] = ApprovalJoin(allVotes.Select(x => x.UserPublicId?.ToString())),
            ["nombre_decisor"] = ApprovalJoin(allVotes.Select(x => x.UserDisplayName)), ["email_decisor"] = ApprovalJoin(allVotes.Select(x => x.UserEmail)),
            ["designado"] = FirstText(ReportUserPresentation.Join(cycle.Flows.SelectMany(f => ApprovalReportObligations(f)
                .Select(entry => ApprovalAssignee(f, entry.Definition, legacyAssignees))))),
            ["designado_id"] = ApprovalJoin(cycle.Flows.SelectMany(ApprovalReportObligations).Select(x => (x.Definition.UserId ?? x.Definition.GroupId)?.ToString()))
        };
        var targetLines = new List<string>();
        void Target(string key, string label, ApprovalReportReference? target)
        {
            row[key] = FirstText(target?.Name); row[key + "_id"] = FirstText(target?.Id.ToString());
            if (target is not null)
                targetLines.Add($"{label}: {FirstText(target.Name)} (Código: {FirstText(target.Code)} - ID: {target.Id})");
        }
        Target("persona", "Identidad", snapshot?.Targets?.Person);
        row["legajo"] = FirstText(snapshot?.Targets?.Person?.Code);
        if (!string.IsNullOrWhiteSpace(snapshot?.Targets?.Person?.Code))
            targetLines.Add($"Legajo: {snapshot.Targets.Person.Code}");
        Target("cuenta", "Cuenta", snapshot?.Targets?.Account);
        Target("aplicacion", "Aplicación", snapshot?.Targets?.Application);
        Target("plataforma_tecnica", "Plataforma Técnica", snapshot?.Targets?.Platform);
        Target("conector", "Conector", snapshot?.Targets?.Connector);
        Target("rol_tecnico", "Rol Técnico", snapshot?.Targets?.Role);
        Target("permiso_tecnico", "Permiso Técnico", snapshot?.Targets?.Permission);
        row["contexto_afectado"] = FirstText(string.Join('\n', targetLines));
        if (mode != "decisiones")
        {
            row["flujo"] = ApprovalJoin(cycle.Flows.Select(x => x.Workflow.PublicId.ToString()));
            row["accion_politica"] = ApprovalJoin(cycle.Flows.Select(x => FirstText(x.Snapshot?.FlowOperation, x.Workflow.OperationType)));
            row["estado_flujo"] = ApprovalJoin(cycle.Flows.Select(x => ApprovalWorkflowStatus(x.Workflow.Status)));
            row["vigencia_flujo"] = ApprovalJoin(cycle.Flows.Select(x => x.Workflow.IsCurrent ? "Vigente" : "Sustituido"));
            row["autoaprobacion_permitida"] = ApprovalJoin(cycle.Flows.Select(x => x.Workflow.AllowRequesterSelfApproval ? "Sí" : "No"));
        }
        return row;
    }

    private static string? ApprovalResourceCode(ApprovalWorkflow workflow, ApprovalReportSnapshot? snapshot)
    {
        if (!string.IsNullOrWhiteSpace(snapshot?.ResourceCode)) return snapshot.ResourceCode;
        var target = workflow.ResourceType switch
        {
            nameof(Person) => snapshot?.Targets?.Person,
            nameof(Account) => snapshot?.Targets?.Account,
            nameof(BusinessApplication) => snapshot?.Targets?.Application,
            nameof(TechnicalPlatform) => snapshot?.Targets?.Platform,
            nameof(Connector) => snapshot?.Targets?.Connector,
            nameof(TechnicalRole) => snapshot?.Targets?.Role,
            nameof(TechnicalPermission) => snapshot?.Targets?.Permission,
            _ => null
        };
        return target is not null && target.Id == workflow.ResourceId ? target.Code : null;
    }

    private static string ApprovalResourceTypeLabel(string resourceType)
    {
        return ApprovalResourceTypeLabels.GetValueOrDefault(resourceType, FirstText(resourceType));
    }

    private static IReadOnlyDictionary<string, string> BuildApprovalResourceTypeLabels()
    {
        var labels = ModelBusinessActionCatalog.All
            .GroupBy(item => item.EntityType, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First().EntityLabel, StringComparer.OrdinalIgnoreCase);
        labels[nameof(AccessRemediationTask)] = "Tarea de remediación de acceso";
        return labels;
    }

    private static string ApprovalResourceLabel(string? resource, string resourceCode)
    {
        var label = FirstText(resource, "Recurso sin descripción histórica");
        if (resourceCode == "—") return label;
        var codeSuffix = $" ({resourceCode})";
        return label.EndsWith(codeSuffix, StringComparison.OrdinalIgnoreCase)
            ? label[..^codeSuffix.Length].TrimEnd()
            : label;
    }

    private sealed record ApprovalReportObligation(int Level, ApprovalLevelDefinition Definition, ApprovalReportVote? Vote, Guid? ObligationId = null);

    private static int ResolvedApprovalLevels(ApprovalReportFlow flow) =>
        ApprovalReportObligations(flow).GroupBy(entry => entry.Level).Count(level =>
            level.Any(entry => entry.Vote?.Decision == "Rejected")
            || (flow.Workflow.Resolution?.RequiresAny(level.Key) == true
                ? level.Any(entry => entry.Vote?.Decision == "Approved") : level.All(entry => entry.Vote is not null)));

    private static IEnumerable<ApprovalReportObligation> ApprovalReportObligations(ApprovalReportFlow flow)
    {
        if (flow.Workflow.Resolution is { Obligations.Count: > 0 } resolution)
            return resolution.Obligations.Select(x => new ApprovalReportObligation(x.Level,
                new ApprovalLevelDefinition { Label = x.Label, UserId = x.UserId, GroupId = x.GroupId, SourceId = x.Responsibilities.FirstOrDefault() },
                flow.Votes.SingleOrDefault(vote => vote.ObligationId == x.Id), x.Id));
        return flow.Workflow.Levels.Select((level, index) => new ApprovalReportObligation(index + 1, level,
            flow.Votes.SingleOrDefault(vote => vote.Level == index + 1)));
    }

    private void AddApprovalDecision(Dictionary<string, string> row, ApprovalReportFlow flow,
        ApprovalLevelDefinition assigned, ApprovalReportVote? vote, int level, string outcome,
        IReadOnlyDictionary<Guid, ReportUserIdentity> legacyAssignees)
    {
        row["__sort_id"] += ":" + level.ToString("D4", CultureInfo.InvariantCulture);
        row["nivel"] = level.ToString(CultureInfo.InvariantCulture); row["designado"] = ApprovalAssignee(flow, assigned, legacyAssignees);
        row["tipo_designado"] = assigned.SourceId is not null || assigned.SourcesByStructureType is not null ? "Responsable" : assigned.UserId.HasValue ? "Usuario" : assigned.GroupId.HasValue ? "Grupo" : "No identificado";
        row["designado_id"] = FirstText((assigned.UserId ?? assigned.GroupId)?.ToString());
        row["decisor"] = ReportUserPresentation.Format(vote?.Username, vote?.UserDisplayName, "Sin decisión"); row["decisor_id"] = FirstText(vote?.UserPublicId?.ToString());
        row["nombre_decisor"] = FirstText(vote?.UserDisplayName); row["email_decisor"] = FirstText(vote?.UserEmail);
        row["fecha_decision"] = FormatDate(vote?.DecidedAt);
        row["decision"] = ApprovalDecisionLabel(flow, vote, level, outcome);
        row["comentario"] = FirstText(vote?.Comment); row["autoaprobacion"] = vote is null ? "No aplica" : vote.SysUserId == flow.Workflow.RequesterSysUserId ? "Sí" : "No";
    }

    private static string ApprovalAssignee(ApprovalReportFlow flow, ApprovalLevelDefinition assigned,
        IReadOnlyDictionary<Guid, ReportUserIdentity> legacyAssignees)
    {
        if (!assigned.UserId.HasValue) return FirstText(assigned.Label);
        if (flow.Assignees.TryGetValue(assigned.UserId.Value, out var frozen))
            return assigned.SourceId is null ? ReportUserPresentation.Format(frozen.Username, frozen.Name)
                : assigned.Label + "\n" + ReportUserPresentation.Format(frozen.Username, frozen.Name);
        if (legacyAssignees.TryGetValue(assigned.UserId.Value, out var user))
            return ReportUserPresentation.Format(user.Username, user.PersonName);
        return string.IsNullOrWhiteSpace(assigned.Label) ? "Usuario sin nombre conservado"
            : assigned.Label + " (usuario sin nombre conservado)";
    }

    private static string ApprovalDecisionLabel(ApprovalReportFlow flow, ApprovalReportVote? vote, int level, string outcome)
    {
        if (vote is not null) return ApprovalVoteLabel(vote.Decision);
        if (flow.Workflow.Resolution?.RequiresAny(level) == true
            && flow.Votes.Any(x => x.Level == level && x.Decision == "Approved"))
            return "No intervino; nivel aprobado por otro aprobador";
        if (flow.Workflow.Resolution?.BlockReason is not null && flow.Workflow.IsCurrent) return "Aprobación bloqueada";
        if (outcome == "Rechazada") return "No intervino; propuesta rechazada";
        if (flow.Workflow.IsCurrent && !flow.Workflow.IsDeleted && flow.Workflow.Status == "Pending")
        {
            if (level == flow.Workflow.CurrentLevel) return "Pendiente";
            if (level > flow.Workflow.CurrentLevel) return "En espera de nivel anterior";
        }
        return "Sin decisión registrada";
    }

    private static bool MatchesApprovalDecision(string label, string filter) => label.Equals(filter, StringComparison.OrdinalIgnoreCase)
        || filter.Equals("No intervino", StringComparison.OrdinalIgnoreCase) && label.StartsWith("No intervino", StringComparison.OrdinalIgnoreCase);

    private static string ApprovalJoin(IEnumerable<string?> values) => FirstText(string.Join(", ", values
        .Where(x => !string.IsNullOrWhiteSpace(x) && x != "—").Distinct(StringComparer.OrdinalIgnoreCase)));
    private static string ApprovalVoteLabel(string decision) => decision == "Approved" ? "Aprobada" : decision == "Rejected" ? "Rechazada" : "No informada";
    private static string ApprovalWorkflowStatus(string status) => status switch
    {
        "Pending" => "Pendiente", "Approved" => "Aprobado", "Rejected" => "Rechazado", "Cancelled" => "Cancelado", "Superseded" => "Sustituido", _ => "No informado"
    };
    private static string ApprovalExecutionStatus(string status) => status switch
    {
        "Applied" => "Aplicada", "Accepted" => "Pendiente de aplicación", "Withdrawn" => "Retirada",
        "PendingApproval" => "Pendiente de aprobación",
        "Queued" => "En cola", "Paused" => "En pausa", "Rejected" => "Rechazada", "Cancelled" => "Cancelada",
        "Failed" => "Con error", "Scheduled" => "Programada", "Retry" => "Pendiente de reintento", _ => StatusLabel(status)
    };

    private static IReadOnlyDictionary<string, string> BuildApprovalReportKpis(IReadOnlyList<Dictionary<string, string>> rows) => new Dictionary<string, string>
    {
        ["Solicitudes/ciclos"] = rows.Select(x => x["ciclo"]).Distinct().Count().ToString(CultureInfo.InvariantCulture),
        ["Pendientes"] = rows.Where(x => x["resultado_solicitud"] == "Pendiente").Select(x => x["ciclo"]).Distinct().Count().ToString(CultureInfo.InvariantCulture),
        ["Bloqueadas"] = rows.Where(x => x["resultado_solicitud"] == "Aprobación bloqueada").Select(x => x["ciclo"]).Distinct().Count().ToString(CultureInfo.InvariantCulture),
        ["Aprobadas"] = rows.Where(x => x["resultado_solicitud"] == "Aprobada").Select(x => x["ciclo"]).Distinct().Count().ToString(CultureInfo.InvariantCulture),
        ["Rechazadas"] = rows.Where(x => x["resultado_solicitud"] == "Rechazada").Select(x => x["ciclo"]).Distinct().Count().ToString(CultureInfo.InvariantCulture),
        ["Filas de detalle"] = rows.Count.ToString(CultureInfo.InvariantCulture),
        ["Solicitantes"] = rows.Select(x => x["solicitante_id"]).Where(x => x != "—").Distinct().Count().ToString(CultureInfo.InvariantCulture)
    };
}
