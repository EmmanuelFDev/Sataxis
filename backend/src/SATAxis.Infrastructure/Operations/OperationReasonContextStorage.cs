using System.Text.Json;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

internal static class OperationReasonContextStorage
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public static OperationReasonContext? Read(string? json)
    {
        if (string.IsNullOrWhiteSpace(json) || json == "{}") return null;
        return JsonSerializer.Deserialize<OperationReasonContext>(json, Options)
            ?? throw new InvalidOperationException("La tarea no conserva una procedencia de Motivo válida.");
    }

    public static string Write(OperationReasonContext context) => JsonSerializer.Serialize(context, Options);

    public static string ReadReason(string payload)
    {
        using var document = JsonDocument.Parse(payload);
        return document.RootElement.TryGetProperty("reason", out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty : string.Empty;
    }

    public static OperationReasonContext? ReadReused(string payload, Guid originId)
    {
        using var document = JsonDocument.Parse(payload);
        var context = document.RootElement.TryGetProperty("reasonContext", out var saved) && saved.ValueKind == JsonValueKind.Object
            ? Read(saved.GetRawText()) : null;
        return context is null ? null : context with
        {
            Origin = context.AuthorKind == "Human" ? "HumanReused" : context.Origin,
            OriginTaskId = originId
        };
    }

    public static async Task<OperationReasonContext?> FromOriginAsync(SataxisDbContext db, long originId,
        string? reason, bool required, CancellationToken ct)
    {
        var origin = await ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.Id == originId && !x.IsDeleted)
            .Select(x => new { x.PublicId, x.PayloadJson, UserId = x.RequestedBySysUserId })
            .SingleOrDefaultAsync(ct)
            ?? throw new InvalidOperationException("No se encontró el trabajo de origen de la operación de acceso.");
        var inherited = OperationReasonContinuation.FromPayload(origin.PayloadJson, origin.PublicId);
        // Una tarea de acceso puede ser compartida por varios orígenes: no atribuirle
        // la procedencia de otro Motivo que haya llegado después.
        if (inherited is not null && string.Equals(inherited.Reason.Trim(), reason?.Trim() ?? string.Empty, StringComparison.Ordinal))
            return inherited.Context with { Required = required };
        var initiator = origin.UserId is long userId
            ? await db.SysUsers.IgnoreQueryFilters().AsNoTracking().Where(x => x.Id == userId)
                .Select(x => (Guid?)x.PublicId).SingleOrDefaultAsync(ct) : null;
        if (string.IsNullOrWhiteSpace(reason))
            return new("Absent", initiator.HasValue ? "Human" : "Unknown", initiator, "None", null, origin.PublicId, required);
        return new("Unknown", initiator.HasValue ? "Human" : "Unknown", initiator, "Unknown", null, origin.PublicId, required);
    }

    public static OperationReasonContext Waiting(IReadOnlyList<ApprovalLevelDefinition> levels,
        OperationReasonContext? existing, Guid? originTaskId, Guid? initiatorUserId) =>
        (existing ?? new("Absent", initiatorUserId.HasValue ? "Human" : "Unknown", initiatorUserId,
            "None", null, originTaskId, true)) with
        {
            Required = true,
            DeferredApprovalLevels = levels.ToArray(),
            OriginTaskId = existing?.OriginTaskId ?? originTaskId,
            InitiatorUserId = existing?.InitiatorUserId ?? initiatorUserId,
            InitiatorKind = existing?.InitiatorUserId.HasValue == true ? existing.InitiatorKind
                : initiatorUserId.HasValue ? "Human" : existing?.InitiatorKind ?? "Unknown"
        };
}
