using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class ApplicationConnectorAccountRecipientAccessService
{
    public async Task<UseCaseResponse> GetDeferredLogicalAccountRequirementAsync(
        Guid deviationId,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var context = await ReadDeferredLogicalAccountRequirementAsync(deviationId, cancellationToken);
            return context is null
                ? UseCaseResponse.NotFound("No se encontró un Requisito de Cuenta pendiente.")
                : UseCaseResponse.Ok(context.Preview);
        }
        catch (InvalidOperationException error)
        {
            return UseCaseResponse.Conflict(error.Message);
        }
    }

    public async Task<UseCaseResponse> ResolveDeferredLogicalAccountRequirementAsync(
        Guid deviationId,
        ResolveDeferredLogicalAccountRequirementRequest request,
        CancellationToken cancellationToken = default)
    {
        if (request.Decision is null)
            return UseCaseResponse.BadRequest("Debe indicar cómo resolver la Cuenta pendiente.");
        if (request.Decision.Mode == LogicalAccountDecisionMode.Deferred)
            return UseCaseResponse.BadRequest("El Requisito de Cuenta ya está pendiente. Seleccione una forma de resolverlo ahora.");

        try
        {
            return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
            {
                await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
                var context = await ReadDeferredLogicalAccountRequirementAsync(deviationId, ct);
                if (context is null)
                    return UseCaseResponse.NotFound("No se encontró un Requisito de Cuenta pendiente.");

                var accepted = (await LogicalAccountDecisionValidation.AcceptAsync(
                    _db,
                    _requester?.SysUserPublicId,
                    [request.Decision],
                    [context.Preview],
                    ct)).Single();
                var response = await BuildLogicalAccountCreationAsync(
                    context.Registration,
                    new LogicalAccountResolutionSelection(
                        context.Registration.PublicId,
                        context.Incident.Id,
                        Convert.ToBase64String(context.Incident.RowVersion),
                        context.CauseIds),
                    ct,
                    decisionOverride: accepted);
                return response;
            }, cancellationToken, IsolationLevel.Serializable);
        }
        catch (ValidationException error) { return UseCaseResponse.BadRequest(error.Message); }
        catch (ResourceVersionConflictException error) { return UseCaseResponse.Conflict(error.Message); }
        catch (InvalidOperationException error) { return UseCaseResponse.Conflict(error.Message); }
        catch (DbUpdateException)
        {
            return UseCaseResponse.Conflict("El Requisito de Cuenta cambió mientras se resolvía. Actualice la notificación e intente nuevamente.");
        }
    }

    private async Task<DeferredLogicalAccountRequirementContext?> ReadDeferredLogicalAccountRequirementAsync(
        Guid deviationId,
        CancellationToken ct)
    {
        var incident = await _db.AccessDeviations.AsNoTracking().SingleOrDefaultAsync(row =>
            row.PublicId == deviationId && !row.IsDeleted, ct);
        if (incident is null) return null;
        if (!RecipientAccountDeviationTypes.Contains(incident.DeviationType)
            || !ActiveRecipientAccountDeviationStatuses.Contains(incident.Status)
            || !incident.PersonId.HasValue
            || !incident.BusinessApplicationConnectorId.HasValue)
            throw new InvalidOperationException("La incidencia ya no requiere resolver una Cuenta receptora.");

        var registrations = await FormalLogicalAccountCause.ReadPendingAsync(
            _db,
            incident.PersonId.Value,
            incident.BusinessApplicationConnectorId.Value,
            ct);
        var registration = registrations.FirstOrDefault(row => row.EntityId == incident.Id);
        if (registration is null)
            throw new InvalidOperationException("La incidencia no conserva un Requisito de Cuenta pendiente.");

        var cause = FormalLogicalAccountCause.Read(registration);
        var origin = await ExecutionQueueDependencyQuery.ReadCommittedForIds(
                _db,
                [registration.ParentExecutionQueueItemId!.Value])
            .AsNoTracking()
            .SingleAsync(row => !row.IsDeleted, ct);
        if (!(await cause.ReadEffectiveScopeAsync(_db, origin, null, ct)).HasTechnicalTargets)
            throw new InvalidOperationException("La operación original ya no requiere una Cuenta para este destino.");

        var relation = await _db.BusinessApplicationConnectors.AsNoTracking()
            .Include(row => row.BusinessApplication)
            .Include(row => row.Connector).ThenInclude(row => row.TechnicalConnection)
                .ThenInclude(row => row.TechnicalPlatform)
            .SingleOrDefaultAsync(row => row.Id == cause.RelationshipId && !row.IsDeleted, ct)
            ?? throw new InvalidOperationException("El destino del Requisito de Cuenta ya no está disponible.");
        if (relation.Connector.Id != cause.ConnectorId
            || relation.Connector.TechnicalConnectionId != cause.ConnectionId)
            throw new InvalidOperationException("El Conector o la Conexión Técnica del requisito cambió.");

        var person = await _db.Persons.AsNoTracking().SingleAsync(row => row.Id == cause.PersonId && !row.IsDeleted, ct);
        var candidates = await LogicalAccountCandidates.ReadAsync(
            _db,
            cause.PersonId,
            cause.ConnectorId,
            cause.ConnectionId,
            ct);
        var (proposedName, reusable, nameIssue, namePolicyRevision) =
            await FindAutomaticAccountCandidateAsync(_db, person, relation.Connector, ct);
        var automaticExistingLink = await LogicalAccountCandidates.AutomaticLinkEnabledAsync(_db, ct);
        var candidateDtos = candidates.Select(account => new LogicalAccountCandidateDto(
            account.PublicId,
            account.Username,
            account.Domain,
            LogicalAccountCandidates.CanLinkAutomatically(account, cause.PersonId),
            account.IdentityRevision,
            account.RowVersion)).ToArray();

        var status = incident.DeviationType == AccessDeviationTypes.AmbiguousRecipientAccount
            ? LogicalAccountRequirementStatus.AmbiguousAccount
            : candidates.Length > 0
                ? LogicalAccountRequirementStatus.ReusableAccount
                : LogicalAccountRequirementStatus.MissingAccount;
        var causeIds = registrations.Where(row => row.EntityId == incident.Id)
            .Select(row => row.PublicId).Order().ToArray();
        var previewVersion = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Incident = incident.PublicId,
            IncidentVersion = Convert.ToBase64String(incident.RowVersion),
            CauseIds = causeIds,
            Application = relation.BusinessApplication.PublicId,
            ApplicationVersion = Convert.ToBase64String(relation.BusinessApplication.RowVersion),
            Connector = relation.Connector.PublicId,
            ConnectorVersion = Convert.ToBase64String(relation.Connector.RowVersion),
            Connection = relation.Connector.TechnicalConnection.PublicId,
            ConnectionVersion = Convert.ToBase64String(relation.Connector.TechnicalConnection.RowVersion),
            ProposedName = proposedName,
            NamePolicyRevision = namePolicyRevision,
            Candidates = candidateDtos.Select(row => new
            {
                row.AccountId,
                row.IdentityRevision,
                RowVersion = Convert.ToBase64String(row.RowVersion)
            }).ToArray(),
            AutomaticExistingLink = automaticExistingLink
        })));
        var assignee = await new LogicalAccountIncidentAssignment(_db)
            .ReadApplicationTechnicalOwnerAsync(relation.BusinessApplication, ct);
        var preview = new LogicalAccountRequirementPreviewDto(
            relation.BusinessApplication.PublicId,
            relation.BusinessApplication.Name,
            relation.Connector.PublicId,
            relation.Connector.Name,
            cause.EffectiveAt,
            cause.Decision?.IsReturn ?? false,
            status,
            proposedName,
            nameIssue,
            previewVersion,
            namePolicyRevision,
            assignee,
            reusable?.PublicId,
            relation.Connector.TechnicalConnection.TechnicalPlatform?.Name,
            reusable?.IdentityRevision,
            relation.Connector.TechnicalConnection.PublicId,
            relation.Connector.TechnicalConnection.Name,
            candidateDtos,
            automaticExistingLink && candidateDtos.Length == 1 && candidateDtos[0].CanLinkAutomatically);
        return new(incident, registration, causeIds, preview);
    }

    private sealed record DeferredLogicalAccountRequirementContext(
        AccessDeviation Incident,
        ExecutionQueueItem Registration,
        Guid[] CauseIds,
        LogicalAccountRequirementPreviewDto Preview);
}
