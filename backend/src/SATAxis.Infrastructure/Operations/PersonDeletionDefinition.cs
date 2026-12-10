using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

internal sealed record PersonDeletionDefinition(long PersonId, string AssignmentsJson,
    PersonDeletionVersion[] Accounts, PersonDeletionVersion[] Connections, PersonDeletionVersion[] Recipients,
    bool DeactivatesAccounts, ModelApprovalTechnicalTarget[] AccountTargets)
{
    internal const string Variant = "PersonDeletionModel";
    internal const string CleanupKey = "personDeletionCleanupApplied";

    internal static async Task<PersonDeletionDefinition> CaptureAsync(SataxisDbContext db, long personId, CancellationToken ct)
    {
        var accounts = await db.Accounts.IgnoreQueryFilters().AsNoTracking()
            .Where(x => !x.IsDeleted && x.PersonId == personId).OrderBy(x => x.Id)
            .Select(x => new { x.Id, x.RowVersion, x.Status }).ToArrayAsync(ct);
        var ids = accounts.Select(x => x.Id).ToArray();
        var connections = await db.AccountTechnicalConnections.IgnoreQueryFilters().AsNoTracking()
            .Where(x => !x.IsDeleted && ids.Contains(x.AccountId)).OrderBy(x => x.Id)
            .Select(x => new { x.Id, x.RowVersion }).ToArrayAsync(ct);
        var recipients = await db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters().AsNoTracking()
            .Where(x => !x.IsDeleted && x.PersonId == personId).OrderBy(x => x.Id)
            .Select(x => new { x.Id, x.RowVersion, x.AccountTechnicalConnection.AccountId,
                x.BusinessApplicationConnector.BusinessApplicationId, x.BusinessApplicationConnector.ConnectorId }).ToArrayAsync(ct);
        if (recipients.Any(x => !ids.Contains(x.AccountId)))
            throw new ResourceVersionConflictException("Hay un receptor cuya Cuenta no pertenece a la Identidad. Corrija esa relación antes de eliminarla.");
        return new(personId, await PersonEmploymentTermination.CaptureAsync(db, personId, ct),
            accounts.Select(x => new PersonDeletionVersion(x.Id, Convert.ToBase64String(x.RowVersion))).ToArray(),
            connections.Select(x => new PersonDeletionVersion(x.Id, Convert.ToBase64String(x.RowVersion))).ToArray(),
            recipients.Select(x => new PersonDeletionVersion(x.Id, Convert.ToBase64String(x.RowVersion))).ToArray(),
            accounts.Any(x => new[] { "Active", "Activo", "Enabled", "Habilitado", "Habilitada" }.Contains(x.Status)),
            recipients.Select(x => new ModelApprovalTechnicalTarget(x.BusinessApplicationId, x.ConnectorId)).Distinct().ToArray());
    }

    internal IReadOnlyList<ModelChangePolicyScope> Scopes(PersonLinkedUserLifecycle? linkedUser)
    {
        var result = PersonProfileModelCommand.Scopes([ExecutionOperationTypes.Delete], linkedUser).ToList();
        if (Accounts.Length > 0) result.Add(new(nameof(Account), ExecutionOperationTypes.Delete));
        if (DeactivatesAccounts) result.Add(new(nameof(Account), ExecutionOperationTypes.Deactivate));
        return result;
    }

    internal IReadOnlyList<ModelApprovalTargetScope> Targets() => Accounts.Length == 0 ? [] :
        Scopes(null).Where(x => x.EntityType == nameof(Account)).Select(x => new ModelApprovalTargetScope(x, AccountTargets)).ToArray();

    internal static PersonDeletionDefinition? Read(string payload)
    {
        using var document = JsonDocument.Parse(payload);
        return document.RootElement.TryGetProperty("operationVariant", out var variant) && variant.GetString() == Variant
            && document.RootElement.TryGetProperty("modelDefinitionJson", out var definition) && definition.ValueKind == JsonValueKind.String
            ? JsonSerializer.Deserialize<PersonDeletionDefinition>(definition.GetString()!) : null;
    }

    internal async Task RequireCurrentAsync(SataxisDbContext db, CancellationToken ct)
    {
        var current = await CaptureAsync(db, PersonId, ct);
        if (!Accounts.SequenceEqual(current.Accounts) || !Connections.SequenceEqual(current.Connections)
            || !Recipients.SequenceEqual(current.Recipients))
            throw new ResourceVersionConflictException("Las Cuentas o sus vínculos cambiaron después de solicitar la eliminación de la Identidad. Revise y solicite nuevamente el cambio.");
    }
}

internal sealed record PersonDeletionVersion(long Id, string RowVersion);
