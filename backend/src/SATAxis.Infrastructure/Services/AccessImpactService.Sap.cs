using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services.Sap;
using SATAxis.Sap.Contracts;

namespace SATAxis.Infrastructure.Services;

public sealed partial class AccessImpactService
{
    private async Task<ExternalAccountObservation> ResolveSapAccountAsync(Account account,
        AccountTechnicalConnection relation, ConnectorAccountIdentification definition,
        IReadOnlyDictionary<string, string> config, CancellationToken cancellationToken)
    {
        var settings = SapRoleClient.CreateSettings(config);
        settings.Password = "";
        var name = account.Username.Trim().ToUpperInvariant();
        var externalId = settings.Client + ":" + name;
        if (!string.IsNullOrEmpty(relation.ExternalAccountId)
            && (relation.ExternalAccountIdType != "SapClientUserName" || relation.ExternalAccountId != externalId))
            return ExternalAccountObservation.Conflict("La Cuenta o el mandante SAP no coinciden con la vinculación registrada. Revisar la identidad mediante el flujo gobernado.");
        var read = await _sapRoleClient.ReadUserRolesAsync(config, name, cancellationToken);
        if (!SapRoleChangePrecondition.IsCompleteRead(read, name))
            return ExternalAccountObservation.TechnicalError("No se confirmó la Cuenta SAP. " + read.Message,
                JsonSerializer.Serialize(new { read.ErrorCode, read.TechnicalErrorType, read.Returns }));
        return new(1, externalId, "SapClientUserName", definition.ExternalAccountScope, name, "Unknown",
            AccountTechnicalConnectionResolutionStatuses.NaturalKeyVerified, null,
            JsonSerializer.Serialize(new { provider = "SapAbap", client = settings.Client, accountName = name,
                identityKind = "NaturalKey", accountRecreationDetected = false, observedAt = DateTimeOffset.UtcNow }),
            "Cuenta SAP confirmada por mandante y nombre. Esta clave no detecta una eliminación y recreación con el mismo nombre.");
    }

    private async Task<PlatformExecutionResult> ExecuteSapAsync(Connector connector, TechnicalRole? role,
        TechnicalPermission? permission, Account account, string operation, Dictionary<string, string> payload,
        Func<CancellationToken, Task>? beforeMutation, CancellationToken cancellationToken)
    {
        PlatformExecutionResult Reject(string message) => PlatformExecutionResult.Failed(message)
            with { Executed = false, Retryable = false };
        operation = NormalizeOperation(operation);
        if (operation is not ("Query" or "Verify" or "Grant" or "Revoke"))
            return Reject("SAP roles no admite restauración automática ni esta operación.");
        if ((role?.Action ?? permission?.Action) != "SapRoleProfile")
            return Reject("El destino debe representar una asignación de rol PFCG.");
        var mechanism = ConnectorAccessMechanisms.Resolve(connector, role?.AccessMechanismId ?? permission?.AccessMechanismId,
            "SapRoleProfile");
        if (mechanism?.Kind != "SapRoleProfile") return Reject("El mecanismo SAP de roles no está habilitado.");
        var resourceId = role?.TechnicalAccessResourceId ?? permission?.TechnicalAccessResourceId;
        var resource = await _db.TechnicalAccessResources.AsNoTracking().SingleOrDefaultAsync(x => x.Id == resourceId, cancellationToken);
        if (resource is null || resource.TechnicalConnectionId != connector.TechnicalConnectionId
            || (resource.BusinessApplicationId.HasValue
                && resource.BusinessApplicationId != (role?.BusinessApplicationId ?? permission?.BusinessApplicationId))
            || resource.ResourceType != TechnicalAccessResourceTypes.PlatformRole
            || resource.ExternalReferenceType != "SapRole")
            return Reject("El recurso SAP debe identificar un rol PFCG, con tipo externo SapRole, de la misma Conexión y Aplicación.");
        var roleName = resource.ExternalReference;
        if (string.IsNullOrWhiteSpace(roleName) || roleName.Length > 30 || roleName != roleName.Trim()
            || roleName != roleName.ToUpperInvariant() || roleName.Any(char.IsControl))
            return Reject("El recurso requiere el nombre técnico exacto del rol SAP en mayúsculas; no se usa el código del catálogo como sustituto.");
        if (operation is "Grant" or "Revoke" && await _db.TechnicalAccessResources.AsNoTracking()
            .AnyAsync(x => x.Id != resource.Id && x.TechnicalConnectionId == resource.TechnicalConnectionId
                && x.ExternalReferenceType == "SapRole" && x.ExternalReference == roleName, cancellationToken))
            return Reject("El mismo rol SAP está representado por varios recursos. Unificar el destino antes de modificar sus asignaciones.");
        var config = await LoadTechnicalConnectionParameterAsync(connector, cancellationToken);
        var settings = SapRoleClient.CreateSettings(config);
        settings.Password = "";
        var name = account.Username.Trim().ToUpperInvariant();
        var scope = ConnectorAccountIdentification.From(connector, 0).ExternalAccountScope;
        if (payload.GetValueOrDefault("externalAccountId") != settings.Client + ":" + name
            || payload.GetValueOrDefault("externalAccountIdType") != "SapClientUserName"
            || payload.GetValueOrDefault("externalAccountScope") != scope)
            return Reject("La identidad SAP no está confirmada para la Cuenta y el origen actuales.");
        var read = await _sapRoleClient.ReadUserRolesAsync(config, name, cancellationToken);
        if (!SapRoleChangePrecondition.IsCompleteRead(read, name))
            return Reject("No se obtuvo una lectura completa de la Cuenta SAP. " + read.Message) with
            { StructuredOutputJson = JsonSerializer.Serialize(new { read.ErrorCode, read.TechnicalErrorType, read.Returns }) };
        var target = read.Roles.Where(x => string.Equals(x.RoleName, roleName, StringComparison.OrdinalIgnoreCase)).ToArray();
        // La vigencia usa el día operativo local del Worker, no una fecha UTC que puede ser mañana.
        var today = DateTime.Today.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        if (target.Any(x => x.RoleName != roleName || x.ValidFrom == "00000000" || x.ValidTo == "00000000"))
            return Reject("La asignación SAP tiene nombre o vigencia ambiguos. No se interpreta como presencia ni ausencia confirmada.");
        var present = target.Any(x => string.CompareOrdinal(x.ValidFrom, today) <= 0 && string.CompareOrdinal(x.ValidTo, today) >= 0);
        var directTarget = target.Where(x => x.OriginFlag == "").ToArray();
        var directPresent = directTarget.Any(x => string.CompareOrdinal(x.ValidFrom, today) <= 0 && string.CompareOrdinal(x.ValidTo, today) >= 0);
        var inheritedPresent = target.Any(x => x.OriginFlag == "C"
            && string.CompareOrdinal(x.ValidFrom, today) <= 0 && string.CompareOrdinal(x.ValidTo, today) >= 0);
        var observation = JsonSerializer.Serialize(new { permissionPresent = directPresent, effectiveAccessPresent = present, accountName = name,
            directAssignmentPresent = directTarget.Length > 0, isDirectMember = directPresent,
            isInherited = inheritedPresent && !directPresent, hasInheritedAccess = inheritedPresent,
            externalAccountId = settings.Client + ":" + name, externalAccountScope = scope, roleName,
            assignments = target, observedAt = DateTimeOffset.UtcNow, accountRecreationDetected = false });
        if (operation is "Query" or "Verify")
        {
            var expected = payload.GetValueOrDefault("expectedPermissionState");
            var directRevocation = operation == "Verify" && expected == "Absent" && payload.GetValueOrDefault("requestedOperation") == "Revoke";
            var confirmed = directRevocation
                ? directTarget.Length == 0 && target.All(x => x.OriginFlag == "C")
                : directPresent == (expected == "Present");
            return operation == "Verify" && (expected is not ("Present" or "Absent") || !confirmed)
                ? PlatformExecutionResult.VerificationFailed("La lectura SAP no confirmó el estado solicitado.", observation) with { Retryable = false }
                : PlatformExecutionResult.Success(directRevocation && present
                    ? "Se confirmó la ausencia de asignación directa. El acceso sigue presente por el rol compuesto; esa herencia se conserva."
                    : "Se consultó la asignación y vigencia del rol SAP.", observation) with { Executed = false };
        }
        if (connector.ReadOnlyMode || !connector.SupportsRemediation || beforeMutation is null)
            return Reject("La escritura SAP requiere remediación habilitada y una tarea gobernada con registro previo al envío.");
        // El gobierno opera sobre el rol directo completo, como las membresías de otros conectores.
        var request = new SapRoleChangeRequest(name, roleName, operation, today, "99991231")
        {
            Scope = SapRoleChangeScope.DirectRole,
            AccountSourceScope = scope, ExpectedState = SapRoleChangePrecondition.Capture(scope, read)
        };
        // El esperado gobierna asignaciones directas. Retirar un padre sólo reduce su herencia;
        // las asignaciones directas independientes de los hijos se conservan en el plan.
        var result = await new SapRoleWriteService(_db, _sapRoleClient).ExecuteOptimisticAsync(config, request,
            cancellationToken, beforeMutation);
        if (!result.Success && result.ErrorCode == "AssignmentOriginChangeUnsupported")
            payload["failureCode"] = AccessRemediationFailureCodes.SapAssignmentOriginChangeUnsupported;
        if (!result.Success && result.ErrorCode == "RoleNotFound")
            payload["failureCode"] = AccessRemediationFailureCodes.SapRoleNotFound;
        var observedTarget = result.Observed.Where(x => x.RoleName == roleName).ToArray();
        var observedDirect = observedTarget.Where(x => x.OriginFlag == "").ToArray();
        var observedInherited = observedTarget.Any(x => x.OriginFlag == "C"
            && string.CompareOrdinal(x.ValidFrom, today) <= 0 && string.CompareOrdinal(x.ValidTo, today) >= 0);
        var evidence = JsonSerializer.Serialize(new { result.Status, result.ErrorCode, result.TechnicalErrorType,
            result.MutationPossible, result.Before, result.Proposed, result.Observed, result.Returns,
            directAssignmentPresent = result.Success ? (bool?)(observedDirect.Length > 0) : null,
            permissionPresent = result.Success ? (bool?)observedDirect.Any(x => string.CompareOrdinal(x.ValidFrom, today) <= 0
                && string.CompareOrdinal(x.ValidTo, today) >= 0) : null,
            hasInheritedAccess = result.Success ? (bool?)observedInherited : null,
            effectiveAccessPresent = result.Success ? (bool?)observedTarget.Any(x => string.CompareOrdinal(x.ValidFrom, today) <= 0
                && string.CompareOrdinal(x.ValidTo, today) >= 0) : null,
            roleName, externalAccountId = settings.Client + ":" + name, externalAccountScope = scope,
            externalConcurrencyAccepted = true, accountRecreationDetected = false });
        var message = result.Message + (result.Success && operation == "Revoke" && observedInherited
            ? " La asignación directa quedó retirada; el acceso sigue presente por el compuesto y esa herencia se conserva." : "");
        return (result.Success ? PlatformExecutionResult.Success(message, evidence)
            : PlatformExecutionResult.Failed(result.Message, evidence)) with
        { Executed = result.MutationPossible, ExternalMutationPossible = result.MutationPossible, Retryable = false };
    }

    private async Task RecordSapSubmissionAsync(PlatformEvidenceTarget target, Connector connector, Account account,
        Dictionary<string, string> payload, CancellationToken cancellationToken)
    {
        // Se llama bajo el bloqueo SQL por mandante y Cuenta, antes de transmitir al auxiliar.
        // La marca sobrevive a la caída del proceso y bloquea también una tarea nueva para la misma Cuenta.
        if (_db.Database.CurrentTransaction is not null)
            throw new SapRoleWriteBlockedException("BusinessTransactionOpen", "La escritura SAP no puede iniciarse dentro de una transacción de negocio abierta.");
        var name = account.Username.Trim().ToUpperInvariant();
        if (await _db.Set<SapRoleWriteAttempt>().AsNoTracking().IgnoreQueryFilters()
            .AnyAsync(x => x.AccountName == name && x.ResolvedAt == null
                && x.AccessRemediationTask.Status != AccessRemediationStatuses.Verified, cancellationToken))
            throw new SapRoleWriteBlockedException("PreviousOutcomeUncertain", "Existe otra operación SAP con efecto externo posible pendiente de resolver para esta Cuenta.");
        var task = await _db.AccessRemediationTasks.SingleAsync(x => x.Id == target.AccessRemediationTaskId, cancellationToken);
        var currentTask = await _db.AccessRemediationTasks.AsNoTracking().SingleAsync(x => x.Id == task.Id, cancellationToken);
        if (CompletionAuthority(currentTask) != CompletionAuthority(task) || currentTask.Status != task.Status)
            throw new SapRoleWriteBlockedException("TaskChanged", "La tarea SAP cambió antes del envío. No se modificó la plataforma.");
        if (target.QueueContext is { } owner)
        {
            var ownsQueue = await _db.ExecutionQueueItems.AsNoTracking().AnyAsync(x => x.Id == owner.InternalQueueItemId
                && x.PublicId == owner.QueueItemId && x.EntityId == task.Id && x.Attempts == owner.Attempt
                && x.Status == ExecutionQueueStatuses.Running && x.LockedUntil > DateTimeOffset.UtcNow, cancellationToken);
            if (!ownsQueue) throw new SapRoleWriteBlockedException("WorkerLeaseLost", "La reserva del Worker dejó de estar vigente antes del envío SAP.");
        }
        var currentConnector = await _db.Connectors.AsNoTracking().Include(x => x.TechnicalConnection)
            .SingleAsync(x => x.Id == connector.Id, cancellationToken);
        var currentAccount = await _db.Accounts.AsNoTracking().SingleAsync(x => x.Id == account.Id, cancellationToken);
        if (currentConnector.ReadOnlyMode || !currentConnector.SupportsRemediation
            || ConnectorAccountIdentification.From(currentConnector, 0).ExternalAccountScope != payload.GetValueOrDefault("externalAccountScope")
            || currentAccount.IdentityRevision != account.IdentityRevision || currentAccount.Username != account.Username)
            throw new SapRoleWriteBlockedException("AccountSourceChanged", "La Cuenta o el origen SAP cambiaron antes del envío. No se modificó la plataforma.");
        if (task.AccountId != account.Id || task.ConnectorId != connector.Id
            || task.RequiredApprovalCount > task.ApprovalCount || task.RequiresJustification && string.IsNullOrWhiteSpace(task.Justification))
            throw new SapRoleWriteBlockedException("GovernanceChanged", "La tarea SAP ya no conserva la Cuenta, el Conector o la autorización requerida.");
        task.ResultSummary = JsonSerializer.Serialize(new { sapSubmissionRecorded = true, externalMutationStarted = true,
            phase = "Antes de enviar la asignación SAP", accountId = account.PublicId, recordedAt = DateTimeOffset.UtcNow });
        var externalId = payload.GetValueOrDefault("externalAccountId") ?? "";
        if (externalId.Length < 5 || externalId[3] != ':' || externalId[4..] != name)
            throw new SapRoleWriteBlockedException("AccountSourceChanged", "La identidad SAP no permite registrar el envío.");
        _db.Add(new SapRoleWriteAttempt { AccessRemediationTaskId = task.Id, AccountName = name,
            SapClient = externalId[..3], TargetFingerprint = await AccessRemediationObservationTarget.FingerprintAsync(
                _db, task, cancellationToken, requireFailed: false) });
        await _db.SaveChangesAsync(cancellationToken);
        MarkExternalMutationStarted(payload);
    }
}
