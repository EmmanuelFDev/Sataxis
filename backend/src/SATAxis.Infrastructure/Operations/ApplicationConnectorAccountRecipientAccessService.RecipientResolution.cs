using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Application.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class ApplicationConnectorAccountRecipientAccessService
{
    public async Task<UseCaseResponse> ResolveRecipientAccountDeviationAsync(Guid deviationId,
        ResolveRecipientAccountDeviationRequest request, CancellationToken cancellationToken = default)
    {
        if (request.AccountId == Guid.Empty) return UseCaseResponse.BadRequest("Debe seleccionar una Cuenta receptora.");
        if (request.RowVersion is not { Length: 8 }) return UseCaseResponse.BadRequest("Debe indicar la versión original de la incidencia.");
        if (string.IsNullOrWhiteSpace(request.OperationReason) || request.OperationReason.Length > OperationReasonRules.MaximumLength)
            return UseCaseResponse.BadRequest($"Debe indicar un motivo de resolución de hasta {OperationReasonRules.MaximumLength} caracteres.");
        try
        {
            return await ConsoleUpdateExecution.ExecuteAsync(_db, async ct =>
            {
                await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
                var incident = await _db.AccessDeviations.SingleOrDefaultAsync(x => x.PublicId == deviationId && !x.IsDeleted, ct);
                if (incident is null) return UseCaseResponse.NotFound("No se encontró la incidencia de Cuenta receptora.");
                if (!RecipientAccountDeviationTypes.Contains(incident.DeviationType)
                    || !ActiveRecipientAccountDeviationStatuses.Contains(incident.Status)
                    || !incident.PersonId.HasValue || !incident.BusinessApplicationConnectorId.HasValue)
                    return UseCaseResponse.Conflict("La incidencia no admite seleccionar una Cuenta receptora.");
                await ConsoleUpdateExecution.RequireCurrentVersionAsync(_db.Entry(incident), ct);
                UpdateVersion.RequireMatch(Convert.ToBase64String(request.RowVersion), incident.RowVersion);
                var account = await _db.Accounts.SingleOrDefaultAsync(x => x.PublicId == request.AccountId && !x.IsDeleted
                    && x.PersonId == incident.PersonId && x.Person != null && !x.Person.IsDeleted, ct);
                if (account is null) return UseCaseResponse.BadRequest("La Cuenta no pertenece a la Identidad de la incidencia.");
                await ConsoleUpdateExecution.RequireCurrentVersionAsync(_db.Entry(account), ct);
                if (await ValidateAccountMutationAsync(account.Id, ct) is { } blocked) return blocked;
                var causeIds = await ReadLogicalAccountCauseIdsAsync(incident.PersonId.Value, incident.BusinessApplicationConnectorId.Value, ct);
                var before = (await ReadAccountModelAsync(account, ct)) with { Incident = new(incident.Id, incident.PublicId,
                    Convert.ToBase64String(incident.RowVersion), incident.BusinessApplicationConnectorId.Value, incident.Status,
                    incident.DeviationType, incident.BusinessApplicationId, incident.TechnicalPlatformId,
                    causeIds.Length > 0 ? causeIds : null) };
                var target = await ReadIncidentTargetAsync(account, before.Incident, ct);
                var original = before.Recipients.SingleOrDefault(x => x.RelationshipId == target.RelationshipId);
                var proposed = original is null ? target : original with
                { Status = "Active", SelectionSource = ApplicationConnectorAccountRecipientSelectionSources.IncidentResolution };
                var after = before with
                {
                    Incident = before.Incident with { Status = AccessDeviationStatuses.Closed },
                    Recipients = before.Recipients.Where(x => x.RelationshipId != target.RelationshipId).Append(proposed)
                        .OrderBy(x => x.RelationshipId).ToArray()
                };
                var label = string.IsNullOrWhiteSpace(incident.DeviationNumber) ? incident.PublicId.ToString() : incident.DeviationNumber;
                return await PrepareAccountModelChangeAsync(account, before, after, request.OperationReason.Trim(), null, ct,
                    $"Seleccionar Cuenta {account.Username} para la incidencia {label}");
            }, cancellationToken);
        }
        catch (InvalidOperationException error) { return UseCaseResponse.Conflict(error.Message); }
        catch (DbUpdateException) { return UseCaseResponse.Conflict("Otra operación cambió la Cuenta receptora. Recargue los datos antes de continuar."); }
    }

    private async Task ValidateAccountRecipientIncidentAsync(Account account, AccountModelSnapshot before, AccountModelSnapshot after, CancellationToken ct)
    {
        var expected = before.Incident!;
        var current = await _db.AccessDeviations.AsNoTracking().SingleOrDefaultAsync(x => x.Id == expected.Id && !x.IsDeleted, ct);
        if (current is null || current.PublicId != expected.PublicId || current.PersonId != before.PersonInternalId
            || current.BusinessApplicationConnectorId != expected.RelationshipId || current.Status != expected.Status
            || current.DeviationType != expected.DeviationType || current.BusinessApplicationId != expected.BusinessApplicationId
            || current.TechnicalPlatformId != expected.TechnicalPlatformId
            || !ActiveRecipientAccountDeviationStatuses.Contains(current.Status) || !RecipientAccountDeviationTypes.Contains(current.DeviationType)
            || Convert.ToBase64String(current.RowVersion) != expected.RowVersion)
            throw new InvalidOperationException("La incidencia cambió después de solicitar la selección. Debe revisar una propuesta nueva.");
        var causeIds = await ReadLogicalAccountCauseIdsAsync(before.PersonInternalId, expected.RelationshipId, ct);
        if (!causeIds.SequenceEqual(expected.CauseRecordIds ?? []))
            throw new InvalidOperationException("Las causas de la necesidad de Cuenta cambiaron. Revise una propuesta nueva.");
        var currentTarget = await ReadIncidentTargetAsync(account, expected, ct);
        var proposedTarget = after.Recipients.Single(x => x.RelationshipId == expected.RelationshipId);
        if (currentTarget.ApplicationId != proposedTarget.ApplicationId || currentTarget.ConnectorId != proposedTarget.ConnectorId)
            throw new InvalidOperationException("El destino de la incidencia cambió. Debe revisar una propuesta nueva.");
    }

    private async Task<AccountRecipientModelTarget> ReadIncidentTargetAsync(Account account, AccountRecipientIncident incident, CancellationToken ct)
    {
        if (account.AccountType != "Named" || !ActiveEntityStatuses.Contains(account.Status))
            throw new InvalidOperationException("Debe seleccionar una Cuenta personal activa para resolver la incidencia.");
        if (incident.TechnicalPlatformId.HasValue && incident.TechnicalPlatformId != account.TechnicalPlatformId)
            throw new InvalidOperationException("La Cuenta no pertenece a la Plataforma Técnica de la incidencia.");
        var relation = await _db.BusinessApplicationConnectors.AsNoTracking().Where(x => x.Id == incident.RelationshipId && !x.IsDeleted
            && !x.BusinessApplication.IsDeleted && x.BusinessApplication.Status == "Active"
            && !x.Connector.IsDeleted && ActiveEntityStatuses.Contains(x.Connector.Status)
            && !x.Connector.TechnicalConnection.IsDeleted && x.Connector.TechnicalConnection.TechnicalPlatformId == account.TechnicalPlatformId)
            .Select(x => new { x.Id, x.BusinessApplicationId, x.ConnectorId, x.Connector.TechnicalConnectionId,
                ApplicationId = x.BusinessApplication.PublicId,
                ConnectorPublicId = x.Connector.PublicId }).SingleOrDefaultAsync(ct)
            ?? throw new InvalidOperationException("El destino de la incidencia ya no está activo o no es compatible con la Cuenta.");
        if (incident.BusinessApplicationId.HasValue && incident.BusinessApplicationId != relation.BusinessApplicationId)
            throw new InvalidOperationException("La Aplicación de la incidencia no coincide con su destino.");
        if (!await _db.AccountTechnicalConnections.AnyAsync(identity => !identity.IsDeleted && identity.AccountId == account.Id
                && identity.ConnectorId == relation.ConnectorId && identity.TechnicalConnectionId == relation.TechnicalConnectionId
                && identity.ResolutionStatus != AccountTechnicalConnectionResolutionStatuses.Conflict, ct))
            throw new InvalidOperationException("La Cuenta elegida no está asociada al Conector y Conexión Técnica de destino de la incidencia.");
        if (await _db.ApplicationConnectorAccountRecipients.AnyAsync(x => !x.IsDeleted && x.PersonId == account.PersonId
            && x.BusinessApplicationConnectorId == relation.Id
            && (x.AccountTechnicalConnection.AccountId != account.Id || x.Status == RecipientRetirementSnapshot.Retiring), ct))
            throw new InvalidOperationException("El destino ya tiene otra Cuenta receptora o conserva un retiro pendiente.");
        if (await _db.AccountTechnicalConnections.AnyAsync(identity => !identity.IsDeleted && identity.AccountId == account.Id
            && identity.ConnectorId == relation.ConnectorId && (identity.TechnicalConnectionId != relation.TechnicalConnectionId
                || identity.ResolutionStatus == AccountTechnicalConnectionResolutionStatuses.Conflict), ct))
            throw new InvalidOperationException("La Cuenta conserva una identidad incompatible o en conflicto para ese Conector.");
        if (incident.CauseRecordIds is not { Length: > 0 })
        {
            var calculation = await _effectiveAccess.CalculateAsync(account.PersonId!.Value, DateTimeOffset.UtcNow, ct)
                ?? throw new InvalidOperationException("No se pudo calcular el acceso esperado de la Identidad.");
            if (!(await ResolveExpectedPhysicalAccessForConnectorAsync(calculation, relation.BusinessApplicationId, account.TechnicalPlatformId,
                relation.ConnectorId, account.Id, TechnicalPermissionOperationTypes.Grant, ct)).HasTargets)
                throw new InvalidOperationException("La incidencia ya no tiene objetivos físicos esperados para la Cuenta y el destino seleccionados.");
        }
        return new(0, "", relation.Id, 0, relation.ApplicationId, relation.ConnectorPublicId, "Active",
            ApplicationConnectorAccountRecipientSelectionSources.IncidentResolution);
    }

    private static void RequireAccountRecipientShape(AccountModelSnapshot before, AccountModelSnapshot after)
    {
        if (after.Recipients.Select(x => x.RelationshipId).Distinct().Count() != after.Recipients.Count)
            throw new InvalidOperationException("La propuesta contiene destinatarios repetidos.");
        if (before.Incident is { } incident)
        {
            if (!SameAccountModelJson(JsonSerializer.Serialize(after.Incident),
                    JsonSerializer.Serialize(incident with { Status = AccessDeviationStatuses.Closed }))
                || !SameAccountModelJson(JsonSerializer.Serialize(before with { Recipients = after.Recipients, Incident = after.Incident }), JsonSerializer.Serialize(after))
                || before.Recipients.Any(x => !after.Recipients.Any(y => x.RelationshipId == y.RelationshipId))
                || !after.Recipients.Any(x => x.RelationshipId == incident.RelationshipId))
                throw new InvalidOperationException("La selección desde una incidencia sólo puede modificar su destinatario exacto y resolver esa incidencia.");
        }
        else if (after.Incident is not null) throw new InvalidOperationException("La propuesta no conserva la incidencia de origen.");
        foreach (var target in after.Recipients)
        {
            var original = before.Recipients.SingleOrDefault(x => x.RelationshipId == target.RelationshipId);
            var resolution = before.Incident?.RelationshipId == target.RelationshipId;
            var source = resolution ? ApplicationConnectorAccountRecipientSelectionSources.IncidentResolution
                : ApplicationConnectorAccountRecipientSelectionSources.Manual;
            var valid = original is not null ? target == (resolution ? original with { Status = "Active", SelectionSource = source } : original)
                : target.Id == 0 && target.RowVersion == "" && target.IdentityId == 0 && target.Status == "Active" && target.SelectionSource == source;
            if (!valid || before.Incident is not null && original is null && !resolution)
                throw new InvalidOperationException("La propuesta no conserva los vínculos originales ni una asignación de destinatarios válida.");
        }
    }

    private sealed record AccountRecipientIncident(long Id, Guid PublicId, string RowVersion, long RelationshipId, string Status,
        string DeviationType, long? BusinessApplicationId, long? TechnicalPlatformId,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid[]? CauseRecordIds = null);
}
