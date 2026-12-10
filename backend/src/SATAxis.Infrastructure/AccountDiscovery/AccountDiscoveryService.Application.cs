using System.Data;
using System.Diagnostics;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.AccountDiscovery;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Diagnostics;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.AccountDiscovery;

public sealed partial class AccountDiscoveryService
{
    private async Task<bool> ApplyObservationAsync(Plan plan, AccountDiscoveryObservation sourceObservation, AccountDiscoveryMatch match, CancellationToken ct,
        ActiveDirectoryAccountIdentityVerificationSession? verificationSession, long? ownershipTaskId = null, bool? externalVerified = null,
        AccountDiscoverySource? verifiedSource = null)
    {
        bool verified;
        var verificationWatch = Stopwatch.StartNew();
        try
        {
            verified = externalVerified ?? await CertificationPerformanceSession.MeasureAsync("descubrimiento.verificacionexterna", plan.Policy.ConnectorId,
                () => verificationSession is null ? sources.VerifyAsync(plan.Source!, match.Identity, ct)
                    : verificationSession.VerifyAsync(match.Identity));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception) { verified = false; }
        finally
        {
            var elapsed = verificationWatch.ElapsedMilliseconds;
            plan.ExternalVerificationMilliseconds += elapsed;
            plan.ExternalVerificationCount++;
            plan.ExternalVerificationMaxMilliseconds = Math.Max(plan.ExternalVerificationMaxMilliseconds, elapsed);
            if (elapsed >= 5000) plan.SlowExternalVerificationCount++;
        }
        var applicationWatch = Stopwatch.StartNew();
        using var localApplicationTiming = CertificationPerformanceSession.Measure("descubrimiento.aplicacionlocal", plan.Policy.ConnectorId);
        if (!verified)
        {
            var observation = db.Entry(sourceObservation).State == EntityState.Detached
                ? await db.AccountDiscoveryObservations.SingleAsync(x => x.Id == sourceObservation.Id, ct)
                : sourceObservation;
            observation.Status = "ExternalIdentityChanged";
            observation.Message = "No se pudo confirmar el mismo objeto y nombre antes de atribuirlo. La Cuenta no se atribuyó.";
            await db.SaveChangesAsync(ct);
            RecordApplicationTime(plan, applicationWatch);
            localApplicationTiming?.Complete();
            return false;
        }
        var applied = await SataxisEfTransaction.ExecuteAsync(db, async token =>
        {
            // Mismo orden de bloqueo que registra o aplica cambios de principal y de titularidad.
            using (var lockTiming = CertificationPerformanceSession.Measure("descubrimiento.esperabloqueomodelo", plan.Policy.ConnectorId))
            {
                await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(db, token);
                lockTiming?.Complete();
            }
            // Un interbloqueo limpia el seguimiento del contexto antes del reintento.
            // Recuperar la observación en cada intento evita escribir sobre una instancia desacoplada.
            var observation = await db.AccountDiscoveryObservations.SingleAsync(x => x.Id == sourceObservation.Id, token);
            var currentPolicy = await policies.ReadAsync(plan.Policy.ConnectorId, token);
            var currentSource = await sources.LoadAsync(plan.Execution.ConnectorId, token);
            var currentInputs = await inputs.ReadAsync(plan.Policy.Policy!, token);
            // La aceptación aprobada puede continuar una corrección técnica ya
            // verificada. Otra modificación entre esa lectura y el commit no queda cubierta.
            if (currentPolicy.Revision != plan.Policy.Revision || currentSource.Revision != (verifiedSource?.Revision ?? plan.Execution.SourceRevision)
                || AccountDiscoveryInputReader.ChangedInputs(plan.Inputs, currentInputs).Count > 0)
            {
                observation.Status = "DependencyChanged";
                observation.Message = "Cambió la política, el origen, una entrada de identificación o una propuesta sobre la Cuenta principal. Inicie una nueva ejecución.";
                await db.SaveChangesAsync(token); return false;
            }
            var owner = match.PersonId;
            if (match.Status == "Unique" && match.CandidatePersonIds.Count > 1
                && await FindResolvableOwnerAsync(plan.Execution.ConnectorId, plan.Execution.ExternalScope,
                    plan.Execution.ExternalAccountIdType, match.Identity, plan.Policy.Policy!.CaseSensitive, token) != owner)
            {
                observation.Status = "DependencyChanged";
                observation.Message = "Cambió el vínculo de Cuenta que resolvía la titularidad. Inicie una nueva ejecución.";
                await db.SaveChangesAsync(token); return false;
            }
            if (match.Status == "Ambiguous")
            {
                var resolution = await (from decision in db.AccountOwnershipResolutions.AsNoTracking()
                    join previous in db.AccountDiscoveryObservations.AsNoTracking() on decision.AccountDiscoveryObservationId equals previous.Id
                    join execution in db.AccountDiscoveryExecutions.AsNoTracking() on previous.AccountDiscoveryExecutionId equals execution.Id
                    where execution.ConnectorId == plan.Execution.ConnectorId && previous.ExternalAccountId == observation.ExternalAccountId
                        && execution.ExternalScope == plan.Execution.ExternalScope && previous.AccountName == observation.AccountName
                        && decision.DependencyRevision == observation.DependencyRevision
                        && (!plan.ResolutionCutoff.HasValue || decision.DecidedAt <= plan.ResolutionCutoff.Value)
                    orderby decision.Id descending
                    select new { decision.Id, decision.PersonId }).FirstOrDefaultAsync(token);
                if (resolution is null) return false;
                if (ownershipTaskId.HasValue && resolution.Id != observation.AccountOwnershipResolutionId) return false;
                owner = await db.Persons.AsNoTracking().Where(x => x.Id == resolution.PersonId).Select(x => (Guid?)x.PublicId).SingleOrDefaultAsync(token);
                if (!owner.HasValue || !match.CandidatePersonIds.Contains(owner.Value)) return false;
                observation.AccountOwnershipResolutionId = resolution.Id;
            }
            if (!owner.HasValue) return false;
            var person = await db.Persons.SingleAsync(x => x.PublicId == owner.Value, token);
            if (!plan.SelectedPeople.Contains(owner.Value))
            {
                observation.PersonId = person.Id; observation.Status = "ResolvedOutsideScope";
                observation.Message = "La resolución vigente atribuye el objeto a otra Identidad fuera de esta campaña; no se incorporaron sus accesos.";
                await db.SaveChangesAsync(token); return true;
            }
            var effectiveScope = verifiedSource?.Identification.ExternalAccountScope ?? plan.Execution.ExternalScope;
            var links = await db.AccountTechnicalConnections.IgnoreQueryFilters().Include(x => x.Account)
                .Where(x => x.ConnectorId == plan.Execution.ConnectorId && x.ExternalScope == effectiveScope
                    && x.ExternalAccountIdType == plan.Execution.ExternalAccountIdType && x.ExternalAccountId == observation.ExternalAccountId)
                .ToArrayAsync(token);
            if (links.Any(x => x.ExternalAccountId != observation.ExternalAccountId || x.Account!.PersonId.HasValue && x.Account.PersonId != person.Id))
            {
                observation.Status = "OwnerConflict"; observation.Message = "El objeto externo tiene otro titular registrado o una identidad incompatible. No se transfiere automáticamente.";
                await db.SaveChangesAsync(token); return false;
            }
            var active = links.Where(x => !x.IsDeleted && !x.Account!.IsDeleted).ToArray();
            if (active.Length > 1)
            {
                observation.Status = "IdentityConflict"; observation.Message = "Hay varios vínculos vigentes para el mismo objeto externo.";
                await db.SaveChangesAsync(token); return false;
            }
            var link = active.SingleOrDefault();
            if (link is null)
            {
                var previousLinks = await db.AccountTechnicalConnections.Include(x => x.Account)
                    .Where(x => x.ConnectorId == plan.Execution.ConnectorId && x.ExternalScope != effectiveScope
                        && x.ExternalAccountId != null && x.ExternalAccountId != "" && !x.Account!.IsDeleted
                        && (x.ExternalAccountId == observation.ExternalAccountId || x.Account.Username == observation.AccountName
                            || x.ObservedAccountName == observation.AccountName)).ToArrayAsync(token);
                if (previousLinks.Length > 0)
                {
                    if (previousLinks.Length != 1 || !AccountIdentityContinuity.CanRevalidate(previousLinks[0],
                        observation.ExternalAccountId, plan.Execution.ExternalAccountIdType, match.Identity.ContinuityEvidenceJson))
                    {
                        observation.Status = "ExternalIdentityChanged";
                        observation.Message = AccountIdentityContinuity.UnverifiedMessage;
                        await db.SaveChangesAsync(token); return false;
                    }
                    link = previousLinks[0];
                }
            }
            if (link is null)
            {
                // Sólo se puede reutilizar una Cuenta que ya estaba vinculada a este Conector.
                // Compartir nombre o Plataforma no prueba por sí mismo ese destino.
                var unresolvedLinks = await db.AccountTechnicalConnections.Include(x => x.Account)
                    .Where(x => x.ConnectorId == plan.Execution.ConnectorId && (x.ExternalAccountId == null || x.ExternalAccountId == "")
                        && x.Account!.Username == observation.AccountName).ToArrayAsync(token);
                unresolvedLinks = unresolvedLinks.Where(x => string.Equals(x.Account!.Username, observation.AccountName, StringComparison.Ordinal)).ToArray();
                if (unresolvedLinks.Length > 1)
                {
                    observation.Status = "IdentityConflict"; observation.Message = "Varias Cuentas locales del Conector tienen el mismo nombre sin identidad resuelta.";
                    await db.SaveChangesAsync(token); return false;
                }
                link = unresolvedLinks.SingleOrDefault();
            }
            var account = link?.Account;
            if (account is not null && (account.AccountType != "Named" || account.PersonId.HasValue && account.PersonId != person.Id))
            {
                observation.Status = "OwnerConflict"; observation.Message = "La Cuenta local vinculada al Conector tiene otro titular o no es una Cuenta personal. No se reasigna automáticamente.";
                await db.SaveChangesAsync(token); return false;
            }
            if (link?.ResolutionStatus is AccountTechnicalConnectionResolutionStatuses.Conflict or AccountTechnicalConnectionResolutionStatuses.Recreated)
            {
                observation.Status = "IdentityConflict"; observation.Message = "El vínculo existente conserva un conflicto de identidad que debe resolverse.";
                await db.SaveChangesAsync(token); return false;
            }
            if (account is not null && await ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking().AnyAsync(x => x.Id != ownershipTaskId
                && x.EntityType == nameof(Account) && x.EntityId == account.Id
                && (x.Status == ExecutionQueueStatuses.Queued || x.Status == ExecutionQueueStatuses.Running || x.Status == ExecutionQueueStatuses.Retry
                    || x.Status == ExecutionQueueStatuses.Paused || x.Status == ExecutionQueueStatuses.Scheduled || x.Status == ExecutionQueueStatuses.Failed), token))
            {
                observation.Status = "PendingAccountChange"; observation.Message = "La Cuenta tiene trabajo gobernado pendiente; no se modifica su titularidad ni identidad.";
                await db.SaveChangesAsync(token); return false;
            }
            if (observation.ExternalAccountId.Length > 512
                || account is not null && (observation.AccountName.Length > 450
                    || observation.AccountName != observation.AccountName.Trim()))
            {
                observation.Status = "IdentityNotRepresentable"; observation.Message = "El nombre o identificador no puede conservarse exactamente en el catálogo local por su longitud o sus espacios en los extremos. No se normalizó ni se atribuyó la Cuenta.";
                await db.SaveChangesAsync(token); return false;
            }
            if (account is null)
            {
                observation.PersonId = person.Id;
                observation.Status = "Uncatalogued";
                observation.Message = "La identidad externa se atribuyó a esta Identidad, pero no existe una Cuenta catalogada en SATAxis. Se informará como exceso sin crear una Cuenta.";
                await db.SaveChangesAsync(token);
                return true;
            }
            if (account.IsMainAccount
                && link!.ResolutionStatus == AccountTechnicalConnectionResolutionStatuses.PendingResolution
                && plan.Inputs.Any(input => input.MainAccount?.AccountId == account.PublicId))
            {
                // La preparación no acreditó una identidad inicial única. Resolverla
                // aquí alteraría una dependencia que este mismo plan ya congeló.
                observation.Status = "IdentityConflict";
                observation.Message = "No se pudo identificar de forma única la Cuenta principal antes de preparar el descubrimiento. Revise su vínculo y las coincidencias del Conector.";
                await db.SaveChangesAsync(token);
                return false;
            }
            if (account.PersonId is null && !ownershipTaskId.HasValue)
            {
                try
                {
                    await ModelChangeAdmissionGuard.RequireWriteAsync(db, nameof(Account), account.Id, token);
                    await ModelChangeAdmissionGuard.RequireWriteAsync(db, nameof(Person), person.Id, token);
                }
                catch (ResourceVersionConflictException)
                {
                    observation.Status = "DependencyChanged";
                    observation.Message = "Existe un cambio pendiente sobre la Cuenta o la Identidad. Resuélvalo antes de aceptar esta titularidad.";
                    await db.SaveChangesAsync(token);
                    return false;
                }
                var governance = await ActionGovernancePolicyResolver.ResolveAsync(db, nameof(Account), ExecutionOperationTypes.UpdateAttributes, token);
                if (governance.ExecutionMode != ActionExecutionModes.Immediate)
                {
                    await PrepareOwnershipApprovalAsync(plan, observation, match, account, link!, person, token);
                    return false;
                }
            }
            if (account.PersonId is null) account.PersonId = person.Id;
            var evidence = JsonSerializer.Serialize(new { DiscoveryExecutionId = plan.Execution.PublicId,
                ObservationId = observation.PublicId, observation.DependencyRevision, Policy = plan.Policy, Inputs = plan.Inputs.Where(x => x.PersonId == owner),
                observation.AccountOwnershipResolutionId, continuity = JsonSerializer.Deserialize<JsonElement>(match.Identity.ContinuityEvidenceJson) });
            link!.ResolutionEvidenceJson = AccountIdentityContinuity.PreserveEvidence(link, evidence, effectiveScope);
            link!.ExternalAccountId = observation.ExternalAccountId;
            link.ExternalAccountIdType = plan.Execution.ExternalAccountIdType;
            link.ExternalScope = effectiveScope;
            link!.ObservedAccountName = observation.AccountName; link.ResolutionStatus = currentSource.VerifiedResolutionStatus;
            link.LastReconciledAt = DateTimeOffset.UtcNow;
            if (!ownershipTaskId.HasValue)
            {
                observation.PersonId = person.Id; observation.AccountId = account.Id; observation.Status = "Applied";
                observation.Message = observation.AccountOwnershipResolutionId.HasValue
                ? "Titularidad resuelta por una decisión humana vigente y aplicada."
                : match.CandidatePersonIds.Count > 1
                    ? "Titularidad confirmada por el vínculo verificado de esta Cuenta y Conector."
                    : "Titularidad única por política aplicada automáticamente.";
            }
            await db.SaveChangesAsync(token);
            if (!ownershipTaskId.HasValue) observation.AccountIdentityRevision = account.IdentityRevision;
            await db.SaveChangesAsync(token);
            OperationReasonContinuation appliedReason;
            if (ownershipTaskId.HasValue)
            {
                var task = await ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking()
                    .Where(item => item.Id == ownershipTaskId.Value)
                    .Select(item => new { item.PublicId, item.PayloadJson }).SingleAsync(token);
                appliedReason = OperationReasonContinuation.FromPayload(task.PayloadJson, task.PublicId)
                    ?? throw new InvalidOperationException("La tarea de titularidad descubierta no conserva la procedencia de Motivo.");
            }
            else appliedReason = await ResolveOwnershipReasonAsync(observation, account, person, token);
            await audit.WriteOperationReasonAsync("ApplyDiscoveredAccountOwnership", nameof(Account), account.PublicId,
                null, new { PersonId = person.PublicId, DiscoveryExecutionId = plan.Execution.PublicId, ObservationId = observation.PublicId,
                    observation.DependencyRevision, observation.AccountOwnershipResolutionId, TaskId = ownershipTaskId },
                appliedReason.Reason, appliedReason.Context, token,
                message: "Se vinculó la identidad externa sin crear receptores, permisos esperados ni tareas de acceso.");
            return true;
        }, ct, IsolationLevel.Serializable);
        RecordApplicationTime(plan, applicationWatch);
        localApplicationTiming?.Complete();
        return applied;
    }

    private static void RecordApplicationTime(Plan plan, Stopwatch watch)
    {
        var elapsed = watch.ElapsedMilliseconds;
        plan.ApplicationMilliseconds += elapsed;
        plan.ApplicationMaxMilliseconds = Math.Max(plan.ApplicationMaxMilliseconds, elapsed);
        if (elapsed >= 5000) plan.SlowApplicationCount++;
    }

    private static string PopulationRevision(IReadOnlyList<AccountDiscoveryPersonInput> values) => AccountDiscoveryInputReader.Hash(
        values.OrderBy(x => x.PersonId).Select(x => new { x.PersonId, x.Revision, x.ErrorCode }));
}
