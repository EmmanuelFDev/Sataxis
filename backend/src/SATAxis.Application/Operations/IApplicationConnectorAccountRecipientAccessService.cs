namespace SATAxis.Application.Operations;

public interface IApplicationConnectorAccountRecipientAccessService
{
    Task<RecipientRetentionReviewPageResult> ReviewUnusedRecipientsPageAsync(
        SATAxis.Application.Abstractions.ExecutionQueueItemDto execution, CancellationToken ct = default)
        => throw new InvalidOperationException("La revisión de vínculos no está disponible.");
    Task<IReadOnlyList<Guid>> GetSynchronizationRecoveryOriginsByInternalIdAsync(long internalPersonId,
        IReadOnlyList<AccountAccessSynchronizationTarget> targets, CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<Guid>>([]);

    Task RecoverSynchronizationOperabilityByInternalIdAsync(long internalPersonId,
        IReadOnlyList<AccountAccessSynchronizationTarget> targets, long internalRequestId,
        IReadOnlyList<Guid> expectedOrigins, CancellationToken ct = default) => Task.CompletedTask;

    Task<IReadOnlyList<AccountAccessSynchronizationTarget>> GetSynchronizationTargetsByInternalIdAsync(
        long internalPersonId, AccountAccessSynchronizationSelection selection, CancellationToken ct = default)
        => throw new NotSupportedException("La selección de destinos no está disponible.");

    Task<PolicyAccessReconciliationResult> QueueAuthorizedSynchronizationByInternalIdAsync(
        long internalPersonId, IReadOnlyList<AccountAccessSynchronizationTarget> targets, string applicationScope,
        string reason, long? internalAuthorizingTaskId, CancellationToken ct = default)
        => throw new NotSupportedException("La sincronización autorizada no está disponible.");

    Task<int> CompleteUnlinkedPlatformSynchronizationByInternalIdAsync(
        long internalSynchronizationTaskId, CancellationToken cancellationToken = default);

    Task CompleteRetirementByInternalIdAsync(long internalRemediationTaskId, CancellationToken cancellationToken = default);

    Task ReevaluateUnusedRecipientsByInternalIdAsync(long internalQueueItemId, CancellationToken cancellationToken = default)
        => throw new NotSupportedException("La reevaluación de vínculos al liberar un trabajo no está disponible.");

    Task<UseCaseResponse> GetAsync(
        Guid personId,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> CreateAccountsByConnectorAsync(
        Guid personId,
        CreatePersonAccountsByConnectorRequest request,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> PreviewAccountCreationApprovalsAsync(Guid personId, CreatePersonAccountsByConnectorRequest request,
        Guid requester, CancellationToken cancellationToken = default)
        => throw new NotSupportedException("La vista previa de aprobadores de Cuenta no está disponible.");

    Task<UseCaseResponse> UpdateAccountAsync(
        Guid personId,
        Guid accountId,
        PutAccountRequest request,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> PatchAccountAsync(Guid personId, Guid accountId,
        System.Text.Json.JsonElement payload, CancellationToken cancellationToken = default);

    Task<UseCaseResponse> AddConnectorAsync(
        Guid personId,
        Guid accountId,
        AddPersonAccountConnectorRequest request,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> ResolveRecipientAccountDeviationAsync(
        Guid deviationId,
        ResolveRecipientAccountDeviationRequest request,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> GetDeferredLogicalAccountRequirementAsync(
        Guid deviationId,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> ResolveDeferredLogicalAccountRequirementAsync(
        Guid deviationId,
        ResolveDeferredLogicalAccountRequirementRequest request,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> UnlinkAsync(
        Guid personId,
        Guid accountId,
        Guid businessApplicationId,
        Guid connectorId,
        SynchronizeApplicationConnectorAccountRecipientAccessRequest request,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> SynchronizeAsync(
        Guid personId,
        Guid accountId,
        Guid businessApplicationId,
        Guid connectorId,
        SynchronizeApplicationConnectorAccountRecipientAccessRequest request,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> ActivateAccountAsync(
        Guid personId,
        Guid accountId,
        ChangePersonAccountStatusRequest request,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> DeactivateAccountAsync(
        Guid personId,
        Guid accountId,
        ChangePersonAccountStatusRequest request,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> DeleteAccountAsync(
        Guid personId,
        Guid accountId,
        ChangePersonAccountStatusRequest request,
        CancellationToken cancellationToken = default
    );

    Task<PersonDeletionAccountResult> RetirePersonDeletionAccountsByInternalIdAsync(long internalPersonId, long[] internalAccountIds,
        long internalAuthorizationTaskId, CancellationToken cancellationToken = default)
        => throw new InvalidOperationException("El servicio no permite coordinar las Cuentas de la eliminación de Identidad.");

    Task<UseCaseResponse> ApplyDeleteAccountByInternalIdAsync(
        long internalAccountId,
        long internalExecutionQueueItemId,
        CancellationToken cancellationToken = default
    );

    Task<PolicyAccessReconciliationScope> MaterializePolicyReconciliationScopeAsync(
        PolicyAccessReconciliationScope scope,
        CancellationToken cancellationToken = default);

    Task<int> SynchronizePolicyAccountsByInternalIdAsync(
        long internalPersonId,
        string reason,
        CancellationToken cancellationToken = default,
        IReadOnlyCollection<Guid>? removedTechnicalPermissionIds = null,
        long? internalOriginExecutionQueueItemId = null,
        IReadOnlyCollection<Guid>? affectedTechnicalPermissionIds = null,
        PolicyAccessReconciliationScope? reconciliationScope = null
    );

    Task<PolicyAccessReconciliationResult> ReconcilePolicyAccountsByInternalIdAsync(
        long internalPersonId,
        string reason,
        CancellationToken cancellationToken = default,
        IReadOnlyCollection<Guid>? removedTechnicalPermissionIds = null,
        long? internalOriginExecutionQueueItemId = null,
        IReadOnlyCollection<Guid>? affectedTechnicalPermissionIds = null,
        PolicyAccessReconciliationScope? reconciliationScope = null,
        bool synchronizePhysicalState = false,
        AccountAccessSynchronizationSelection? synchronizationSelection = null,
        OperationReasonContext? operationReasonContext = null
    );

    Task<ApplicationConnectorAccountRecipientPlatformSynchronizationResult?> CompletePlatformSynchronizationByInternalIdsAsync(
        long internalPersonId,
        long internalApplicationConnectorAccountRecipientId,
        string reason,
        int queriedRoleCount,
        int presentRoleCount,
        int absentRoleCount,
        int queriedPermissionCount,
        int presentPermissionCount,
        int absentPermissionCount,
        CancellationToken cancellationToken = default,
            PolicyAccessReconciliationScope? reconciliationScope = null,
            long? internalOriginExecutionQueueItemId = null,
            OperationReasonContext? operationReasonContext = null
    );
}
