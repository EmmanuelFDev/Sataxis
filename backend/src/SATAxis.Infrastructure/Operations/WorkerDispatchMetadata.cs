using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

internal static class WorkerDispatchMetadata
{
    private const string ResultPropertyName = "workerDispatch";

    public static WorkerDispatchDecisionDto Create(
        string group,
        string mode,
        string status,
        string blockReason,
        string policy,
        int approvalCount,
        int requiredApprovalCount,
        DateTimeOffset? decidedAt = null
    )
    {
        return new(
            group,
            mode,
            status,
            blockReason,
            policy,
            approvalCount,
            requiredApprovalCount,
            decidedAt ?? DateTimeOffset.UtcNow,
            CanRetry(group, mode, status));
    }

    public static WorkerDispatchDecisionDto? Read(
        string? json
    )
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }
        try
        {
            return Validate(JsonSerializer.Deserialize<WorkerDispatchDecisionDto>(json, SerializerOptions));
        }
        catch
        {
            return null;
        }
    }

    public static WorkerDispatchDecisionDto? ReadFromResult(
        string? resultJson
    )
    {
        if (string.IsNullOrWhiteSpace(resultJson))
        {
            return null;
        }
        try
        {
            using var document = JsonDocument.Parse(resultJson);
            if (!TryGetProperty(document.RootElement, ResultPropertyName, out var value)
                || value.ValueKind != JsonValueKind.Object)
            {
                return null;
            }
            return Validate(value.Deserialize<WorkerDispatchDecisionDto>(SerializerOptions));
        }
        catch
        {
            return null;
        }
    }

    public static void WriteToResult(
        IDictionary<string, object?> result,
        WorkerDispatchDecisionDto decision
    )
    {
        result[ResultPropertyName] = decision;
    }

    public static string Serialize(
        WorkerDispatchDecisionDto decision
    )
    {
        return JsonSerializer.Serialize(decision, SerializerOptions);
    }

    private static bool TryGetProperty(
        JsonElement element,
        string propertyName,
        out JsonElement value
    )
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                if (property.Name.Equals(propertyName, StringComparison.OrdinalIgnoreCase))
                {
                    value = property.Value;
                    return true;
                }
            }
        }
        value = default;
        return false;
    }

    private static WorkerDispatchDecisionDto? Validate(
        WorkerDispatchDecisionDto? decision
    )
    {
        return decision is not null
           && !string.IsNullOrWhiteSpace(decision.Group)
           && !string.IsNullOrWhiteSpace(decision.Mode)
           && !string.IsNullOrWhiteSpace(decision.Status)
            ? decision with { CanRetry = CanRetry(decision.Group, decision.Mode, decision.Status) }
            : null;
    }

    private static bool CanRetry(string group, string mode, string status)
        => mode.Equals(WorkerDispatchModes.AutomaticAfterApproval, StringComparison.OrdinalIgnoreCase)
            && (status.Equals(WorkerDispatchStatuses.DispatchFailed, StringComparison.OrdinalIgnoreCase)
                || group.Equals(WorkerDispatchGroups.TechnicalAccessChange, StringComparison.OrdinalIgnoreCase)
                    && status.Equals(WorkerDispatchStatuses.Blocked, StringComparison.OrdinalIgnoreCase));

    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };
}
