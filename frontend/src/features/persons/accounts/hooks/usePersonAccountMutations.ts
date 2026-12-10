import { invalidateOrganizationCatalogs } from '@/shared/utils/invalidateOrganizationCatalogs';
import { useState, useCallback, useRef } from 'react';
import { useQueryClient, QueryClient } from '@tanstack/react-query';
import type { EntityId } from '@/shared/entityId';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { sataxisAlert } from '@/features/dialogs/SataxisDialogs';
import { approvalPreviewConfirmation, catalogApprovalMessage } from '@/shared/governed-operations/approvalPreview';
import { useToastNotification } from '@/shared/hooks/useToastNotification';
import {
  createGovernedPersonAccounts,
  updateGovernedPersonAccount,
  activateGovernedPersonAccount,
  deactivateGovernedPersonAccount,
  deleteGovernedPersonAccount,
  addGovernedPersonAccountConnector,
  synchronizeGovernedApplicationConnectorAccountRecipient,
  synchronizeGovernedAccountAccess,
  previewAccountSynchronizationApprovals,
  unlinkGovernedApplicationConnectorAccountRecipient,
} from '../../api/identityGovernanceRepository';
import type {
  PersonAccountItem,
  PersonAccountRecipientItem,
  AccountGroupData,
} from '../domain/personAccountRecipientTypes';
import type { AccountEditSubmission } from '../domain/accountEditorTypes';
import { previewAccountModelApprovals, saveAccountModel } from '../../api/accountModelRepository';
import type { SaveAccountModelRequest } from '../domain/accountModelTypes';
import { governedModelTaskFeedback } from '@/shared/governed-operations/governedModelChangeFeedback';
import { hasActiveGovernedOperationWork } from '@/shared/governed-operations/governedOperationSchema';
import { useActionExecutionPolicy } from '@/features/access-approval-policy/hooks/useActionExecutionPolicy';
import { confirmOperationReason } from '@/shared/governed-operations/confirmOperationReason';
import { waitForQueryProjection } from '@/shared/query/waitForQueryProjection';

const fallbackQueryClient = new QueryClient();

interface AccountChanges {
  username: string;
  domain?: string | null;
  isPrivileged?: boolean;
  notes?: string | null;
  baseChange?: { reason: string };
  mainAccountChange?: AccountEditSubmission['mainAccountChange'];
  addedConnectors?: { connectorId: EntityId; connectorName: string; reason: string }[];
  preparation?: SaveAccountModelRequest['preparation'];
  removedRecipients?: { recipient: PersonAccountRecipientItem; connectorName: string; reason: string }[];
}

function buildAccountModelRequest(account: PersonAccountItem, changes: AccountChanges): SaveAccountModelRequest {
  if (!account.rowVersion || (account.status !== 'Active' && account.status !== 'Inactive'))
    throw new Error('Vuelva a abrir la Cuenta para obtener su versión y estado antes de guardar.');
  const main = changes.mainAccountChange;
  const reason = changes.baseChange?.reason ?? main?.operationReason
    ?? changes.addedConnectors?.[0]?.reason ?? changes.removedRecipients?.[0]?.reason ?? '';
  return {
    rowVersion: account.rowVersion, status: account.status,
    username: changes.username.trim(), domain: changes.domain?.trim() || null,
    isPrivileged: changes.isPrivileged ?? false, notes: changes.notes?.trim() || '',
    operationReason: reason.trim(),
    mainAccountChange: main ? { isMainAccount: main.isMainAccount,
      currentMainAccountId: main.currentMainAccountId, currentMainAccountRevision: main.currentMainAccountRevision } : null,
    addedConnectorIds: [...new Set((changes.addedConnectors ?? []).map(change => String(change.connectorId)))],
    preparation: changes.preparation,
    removedRecipients: (changes.removedRecipients ?? []).map(({ recipient }) => {
      if (!recipient.rowVersion) throw new Error('Vuelva a abrir la Cuenta para obtener la versión de sus vínculos.');
      return { businessApplicationId: String(recipient.businessApplicationId), connectorId: String(recipient.connectorId), rowVersion: recipient.rowVersion };
    }),
  };
}

export function usePersonAccountMutations(personId: EntityId | null | undefined) {
  const cleanPersonId = personId ? String(personId) : '';
  let queryClient: QueryClient = fallbackQueryClient;
  try {
    queryClient = useQueryClient();
  } catch {
    queryClient = fallbackQueryClient;
  }
  const [isBusy, setIsBusy] = useState(false);
  const modelSaveInFlight = useRef(false);
  const [pendingLifecycle, setPendingLifecycle] = useState<{
    accountId: string;
    action: 'activate' | 'deactivate';
  } | null>(null);
  const { notifyPromise, notifySuccess } = useToastNotification();
  const activatePolicy = useActionExecutionPolicy({ entityType: 'Account', operationType: 'Activate' });
  const deactivatePolicy = useActionExecutionPolicy({ entityType: 'Account', operationType: 'Deactivate' });
  const deletePolicy = useActionExecutionPolicy({ entityType: 'Account', operationType: 'Delete' });
  const synchronizePolicy = useActionExecutionPolicy({ entityType: 'Account', operationType: 'SynchronizeAccess' });
  const unlinkPolicy = useActionExecutionPolicy({ entityType: 'Account', operationType: 'UpdateConnectors' });

  const invalidateQueries = useCallback(async () => {
    if (!cleanPersonId || !queryClient) return;
    await Promise.all([
      invalidateOrganizationCatalogs(queryClient, ['persons', 'accounts', 'technicalRoles', 'technicalPermissions']),
      queryClient.invalidateQueries({ queryKey: ['person-accounts-tab', cleanPersonId] }),
      queryClient.invalidateQueries({ queryKey: ['persons', cleanPersonId, 'accounts'] }),
      queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.persons.keys.accessSummary(cleanPersonId) }),
      queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.persons.keys.currentAccountAccess(cleanPersonId) }),
    ]);
  }, [cleanPersonId, queryClient]);

  const createAccount = useCallback(
    async (payload: {
      username: string;
      domain?: string | null;
      firstConnectorId: string;
      replicate?: boolean;
      preparationApplicationIds?: string[];
      decisions?: { connectorId: string; action: 'Create' | 'UseFirst' | 'UseExisting' | 'Omit'; accountId?: string; rowVersion?: string }[];
      isPrivileged?: boolean;
      isMainAccount?: boolean;
      notes?: string | null;
      reason?: string;
    }) => {
      if (!cleanPersonId || modelSaveInFlight.current) return false;
      modelSaveInFlight.current = true;
      setIsBusy(true);
      try {
        if (payload.decisions?.some(d => d.action === 'UseExisting' && !d.rowVersion))
          throw new Error('Vuelva a abrir el alta para obtener la versión de las Cuentas reutilizadas.');
        const queryKey = DOMAIN_QUERIES.persons.keys.accountsTab(cleanPersonId);
        const existingAccountIds = new Set(
          (queryClient.getQueryData<{ accounts: PersonAccountItem[] }>(queryKey)?.accounts ?? [])
            .map(account => String(account.id)),
        );
        const operation = async () => {
          const response = await createGovernedPersonAccounts(cleanPersonId, {
            username: payload.username.trim(),
            domain: payload.domain?.trim() || null,
            firstConnectorId: payload.firstConnectorId,
            replicate: payload.replicate ?? false,
            preparationApplicationIds: payload.preparationApplicationIds,
            decisions: (payload.decisions ?? []).map((d) => ({
              connectorId: d.connectorId,
              action: d.action,
              accountId: d.accountId || null,
              rowVersion: d.rowVersion || null,
            })),
            isPrivileged: payload.isPrivileged ?? false,
            isMainAccount: payload.isMainAccount,
            notes: payload.notes?.trim() || null,
            reason: payload.reason?.trim() ?? '',
          });
          await invalidateQueries();
          const projected = await waitForQueryProjection<{ accounts: PersonAccountItem[] }>({
            queryClient,
            queryKey,
            predicate: snapshot => Boolean(snapshot?.accounts.some(account =>
              !existingAccountIds.has(String(account.id))
              && String(account.username).trim().toLocaleLowerCase()
                === payload.username.trim().toLocaleLowerCase())),
          });
          return { response, projected };
        };
        const result = await notifyPromise(operation(), {
          loading: 'Creando la Cuenta…',
          success: ({ response, projected }) => projected
            ? 'La Cuenta se creó correctamente.'
            : response.task
              ? governedModelTaskFeedback(response.task)
              : 'La solicitud fue registrada. El cambio se reflejará cuando finalice el procesamiento.',
          errorMessage: 'No se pudo crear la Cuenta gobernada',
        }, {
          duration: 7000,
        });
        return result !== false;
      } finally {
        modelSaveInFlight.current = false;
        setIsBusy(false);
      }
    },
    [cleanPersonId, invalidateQueries, notifyPromise, queryClient],
  );

  const updateAccount = useCallback(
    async (
      account: PersonAccountItem,
      payload: {
        username: string;
        domain?: string | null;
        isPrivileged?: boolean;
        notes?: string | null;
        reason?: string;
      },
    ) => {
      if (!cleanPersonId || account.governedOperations?.some(hasActiveGovernedOperationWork)) return false;
      const accountId = String(account.id ?? '');
      if (!accountId) return false;
      setIsBusy(true);
      try {
        const response = await updateGovernedPersonAccount(cleanPersonId, accountId, account, {
          username: payload.username.trim(),
          domain: payload.domain?.trim() || null,
          isPrivileged: payload.isPrivileged ?? false,
          notes: payload.notes?.trim() || null,
          reason: payload.reason?.trim() ?? '',
        });
        notifySuccess(response?.task ? governedModelTaskFeedback(response.task)
          : response?.changed ? 'El cambio de Cuenta se aplicó correctamente.' : 'No hay cambios para guardar.');
        await invalidateQueries();
        return true;
      } catch (err) {
        void sataxisAlert(
          err instanceof Error ? err.message : 'No se pudo actualizar la Cuenta gobernada.',
          { title: 'Error al actualizar Cuenta', tone: 'danger' },
        );
        return false;
      } finally {
        setIsBusy(false);
      }
    },
    [cleanPersonId, invalidateQueries, notifySuccess],
  );

  const previewAccountChanges = async (account: PersonAccountItem, payload: AccountChanges) => {
    if (!cleanPersonId) throw new Error('No se pudo identificar al titular de la Cuenta.');
    return previewAccountModelApprovals(cleanPersonId, account.id, buildAccountModelRequest(account, payload));
  };
  const previewAddConnector = (account: PersonAccountItem, connectorId: string, applicationIds?: string[]) => previewAccountChanges(account, {
    username: account.username, domain: account.domain, isPrivileged: account.isPrivileged, notes: account.notes,
    ...(applicationIds ? { preparation: { connectorId, applicationIds } }
      : { addedConnectors: [{ connectorId, connectorName: '', reason: '' }] }),
  });
  const saveAccountChanges = useCallback(
    async (account: PersonAccountItem, payload: AccountChanges) => {
      if (!cleanPersonId || modelSaveInFlight.current || account.governedOperations?.some(hasActiveGovernedOperationWork)) return false;
      modelSaveInFlight.current = true;
      setIsBusy(true);
      try {
        const operation = async () => {
          return saveAccountModel(cleanPersonId, account.id, buildAccountModelRequest(account, payload));
        };
        const response = await notifyPromise(operation(), {
          loading: 'Guardando el cambio completo de Cuenta...',
          success: result => !result.changed ? 'No hay cambios para guardar.'
            : result.task ? governedModelTaskFeedback(result.task) : 'El cambio completo de Cuenta se aplicó correctamente.',
          errorMessage: 'No se pudo guardar el cambio de Cuenta',
        }, { presentation: 'toast' });
        if (response === false) return false;
        await invalidateQueries();
        return true;
      } catch {
        return false;
      } finally {
        modelSaveInFlight.current = false;
        setIsBusy(false);
      }
    },
    [cleanPersonId, invalidateQueries, notifyPromise],
  );
  const toggleLifecycle = useCallback(
    async (account: PersonAccountItem, action: 'activate' | 'deactivate') => {
      if (!cleanPersonId || account.governedOperations?.some(hasActiveGovernedOperationWork)) return false;
      const accountId = String(account.id ?? '');
      if (!accountId) return false;
      if (!account.rowVersion) {
        void sataxisAlert('Vuelva a cargar la Cuenta antes de solicitar el cambio de estado.', { title: 'Versión requerida', tone: 'danger' });
        return false;
      }

      const actionText = action === 'activate' ? 'activar' : 'desactivar';
      const accountName = account.username || 'la Cuenta';
      const policy = action === 'activate' ? activatePolicy : deactivatePolicy;
      if (!policy.isReady || !policy.operationReasonMode) return false;
      let writeStarted = false;
      setIsBusy(true);
      try {
        const message = await catalogApprovalMessage(Boolean(policy.requiredApprovalCount), 'Account', accountId,
          action === 'activate' ? 'Activate' : 'Deactivate', `¿Desea ${actionText} la Cuenta ${accountName}?`, account.rowVersion);
        const reason = await confirmOperationReason('edit', {
          mode: policy.operationReasonMode,
          requiredByApproval: policy.operationReasonRequiredByApproval === true,
        }, '', () => {}, {
          title: action === 'activate' ? 'Activar Cuenta' : 'Desactivar Cuenta', message,
          confirmLabel: action === 'activate' ? 'Activar' : 'Desactivar',
        });
        if (reason === null) return false;
        setPendingLifecycle({ accountId, action });
        writeStarted = true;
        const request = action === 'activate'
          ? activateGovernedPersonAccount(cleanPersonId, accountId, account.rowVersion, reason)
          : deactivateGovernedPersonAccount(cleanPersonId, accountId, account.rowVersion, reason);
        const result = await notifyPromise(request, {
          loading: action === 'activate'
            ? `Activando la cuenta "${accountName}"...`
            : `Desactivando la cuenta "${accountName}"...`,
          success: response => response.task ? governedModelTaskFeedback(response.task)
            : response.changed ? 'El cambio de estado de Cuenta se aplicó correctamente.' : 'No hay cambios para guardar.',
          errorMessage: action === 'activate'
            ? 'No se pudo activar la Cuenta'
            : 'No se pudo desactivar la Cuenta',
        }, { presentation: 'toast' });
        if (result === false) return false;
        await invalidateQueries();
        return true;
      } catch (err) {
        if (!writeStarted)
          void sataxisAlert(err instanceof Error ? err.message : 'No se pudieron consultar los aprobadores.',
            { title: 'Cambio de estado de Cuenta', tone: 'danger' });
        return false;
      } finally {
        setPendingLifecycle(null);
        setIsBusy(false);
      }
    },
    [activatePolicy, cleanPersonId, deactivatePolicy, invalidateQueries, notifyPromise],
  );

  const deleteAccount = useCallback(
    async (account: PersonAccountItem) => {
      if (!cleanPersonId || account.governedOperations?.some(hasActiveGovernedOperationWork)) return false;
      const accountId = String(account.id ?? '');
      if (!accountId) return false;

      const accountName = account.username || 'la Cuenta';
      if (!deletePolicy.isReady || !deletePolicy.operationReasonMode) return false;
      setIsBusy(true);
      try {
        const message = await catalogApprovalMessage(Boolean(deletePolicy.requiredApprovalCount), 'Account', accountId, 'Delete',
          `¿Eliminar la Cuenta ${accountName}? Esta acción no se puede deshacer.`);
        const reason = await confirmOperationReason('edit', {
          mode: deletePolicy.operationReasonMode,
          requiredByApproval: deletePolicy.operationReasonRequiredByApproval === true,
        }, '', () => {}, { title: 'Eliminar Cuenta', message, confirmLabel: 'Eliminar' });
        if (reason === null) return false;
        await deleteGovernedPersonAccount(
          cleanPersonId,
          accountId,
          reason,
        );
        await invalidateQueries();
        return true;
      } catch (err) {
        void sataxisAlert(
          err instanceof Error ? err.message : 'No se pudo eliminar la Cuenta.',
          { title: 'Error al eliminar Cuenta', tone: 'danger' },
        );
        return false;
      } finally {
        setIsBusy(false);
      }
    },
    [cleanPersonId, deletePolicy, invalidateQueries],
  );

  const addConnector = useCallback(
    async (accountId: EntityId, connectorId: EntityId, reason: string) => {
      if (!cleanPersonId) return false;
      setIsBusy(true);
      try {
        const response = await addGovernedPersonAccountConnector(cleanPersonId, accountId, {
          connectorId,
          reason: reason.trim(),
        });
        notifySuccess(response.task ? governedModelTaskFeedback(response.task) : 'Los destinatarios de la Cuenta se vincularon correctamente.');
        await invalidateQueries();
        return true;
      } catch (err) {
        void sataxisAlert(
          err instanceof Error ? err.message : 'No se pudo agregar el Conector a la Cuenta.',
          { title: 'Error al agregar Conector', tone: 'danger' },
        );
        return false;
      } finally {
        setIsBusy(false);
      }
    },
    [cleanPersonId, invalidateQueries, notifySuccess],
  );

  const synchronizeRecipient = useCallback(
    async (item: PersonAccountRecipientItem) => {
      if (!cleanPersonId || (item.governedOperations ?? []).some(hasActiveGovernedOperationWork)
        || (item.connectorIdentities ?? []).some(identity => (identity.governedOperations ?? []).some(hasActiveGovernedOperationWork))) return false;
      const accountId = String(item.accountId ?? '');
      const businessApplicationId = String(item.businessApplicationId ?? '');
      const connectorId = String(item.connectorId ?? '');
      if (!accountId || !businessApplicationId || !connectorId) return false;

      if (!synchronizePolicy.isReady || !synchronizePolicy.operationReasonMode) return false;
      setIsBusy(true);
      try {
        const message = `¿Sincronizar el acceso del Conector ${item.connectorName || 'seleccionado'} en ${item.applicationName || 'la Aplicación'}?`;
        const preview = synchronizePolicy.requiredApprovalCount
          ? await previewAccountSynchronizationApprovals(cleanPersonId, accountId, businessApplicationId, connectorId) : null;
        const reason = await confirmOperationReason('edit', {
          mode: synchronizePolicy.operationReasonMode,
          requiredByApproval: synchronizePolicy.operationReasonRequiredByApproval === true,
        }, '', () => {}, {
          title: 'Sincronizar acceso', message, confirmLabel: 'Sincronizar',
          ...(preview ? approvalPreviewConfirmation(preview, message) : undefined),
        });
        if (reason === null) return false;
        const response = await synchronizeGovernedApplicationConnectorAccountRecipient(
          cleanPersonId,
          accountId,
          businessApplicationId,
          connectorId,
          reason.trim(),
        );
        await invalidateQueries();
        notifySuccess(response.synchronization.message);
        return true;
      } catch (err) {
        void sataxisAlert(
          err instanceof Error ? err.message : 'No se pudo sincronizar el acceso del conector.',
          { title: 'Error de sincronización', tone: 'danger' },
        );
        return false;
      } finally {
        setIsBusy(false);
      }
    },
    [cleanPersonId, invalidateQueries, notifySuccess, synchronizePolicy],
  );

  const synchronizeAllRecipients = useCallback(
    async (group: AccountGroupData) => {
      if (!cleanPersonId || group.status !== 'Active' || group.accountDeletionPending
        || (group.source.governedOperations ?? []).some(hasActiveGovernedOperationWork)
        || group.items.some(item => item.status === 'Retiring' || item.accountDeletionPending
          || (item.governedOperations ?? []).some(hasActiveGovernedOperationWork)
          || (item.connectorIdentities ?? []).some(identity =>
            (identity.governedOperations ?? []).some(hasActiveGovernedOperationWork)))) return false;
      const recipients = group.items.filter(item =>
        !item.status || item.status === 'Active' || item.status === 'Activo');
      if (recipients.length === 0) return false;

      if (!synchronizePolicy.isReady || !synchronizePolicy.operationReasonMode) return false;
      setIsBusy(true);
      try {
        const message = `¿Sincronizar las Aplicaciones vinculadas a la Cuenta ${group.accountName}?`;
        const preview = synchronizePolicy.requiredApprovalCount
          ? await previewAccountSynchronizationApprovals(cleanPersonId, String(group.accountId)) : null;
        const reason = await confirmOperationReason('edit', {
          mode: synchronizePolicy.operationReasonMode,
          requiredByApproval: synchronizePolicy.operationReasonRequiredByApproval === true,
        }, '', () => {}, {
          title: 'Sincronizar todas las Aplicaciones', message, confirmLabel: 'Sincronizar',
          ...(preview ? approvalPreviewConfirmation(preview, message) : undefined),
        });
        if (reason === null) return false;
        const response = await synchronizeGovernedAccountAccess(cleanPersonId, String(group.accountId), reason.trim());
        await invalidateQueries();
        notifySuccess(response.synchronization.message);
        return true;
      } catch (err) {
        void sataxisAlert(
          err instanceof Error ? err.message : 'No se pudo actualizar el estado de la sincronización.',
          { title: 'Error de sincronización', tone: 'danger' },
        );
        return false;
      } finally {
        setIsBusy(false);
      }
    },
    [cleanPersonId, invalidateQueries, notifySuccess, synchronizePolicy],
  );

  const unlinkRecipient = useCallback(
    async (account: PersonAccountItem, item: PersonAccountRecipientItem) => {
      if (!cleanPersonId || (item.governedOperations ?? []).some(hasActiveGovernedOperationWork)
        || (item.connectorIdentities ?? []).some(identity => (identity.governedOperations ?? []).some(hasActiveGovernedOperationWork))) return false;
      const accountId = String(item.accountId ?? '');
      const businessApplicationId = String(item.businessApplicationId ?? '');
      const connectorId = String(item.connectorId ?? '');
      if (!accountId || !businessApplicationId || !connectorId) return false;

      if (!unlinkPolicy.isReady || !unlinkPolicy.operationReasonMode) return false;
      setIsBusy(true);
      try {
        const message = `¿Desvincular la Cuenta del Conector ${item.connectorName || 'seleccionado'} en ${item.applicationName || 'la Aplicación'}?`;
        const preview = unlinkPolicy.requiredApprovalCount && item.status !== 'Retiring' && !item.retirement
          ? await previewAccountModelApprovals(cleanPersonId, accountId, buildAccountModelRequest(account, {
            username: account.username, domain: account.domain, isPrivileged: account.isPrivileged, notes: account.notes,
            removedRecipients: [{ recipient: item, connectorName: item.connectorName, reason: '' }],
          })) : null;
        const reason = await confirmOperationReason('edit', {
          mode: unlinkPolicy.operationReasonMode,
          requiredByApproval: unlinkPolicy.operationReasonRequiredByApproval === true,
        }, '', () => {}, {
          title: 'Desvincular Conector', message, confirmLabel: 'Desvincular',
          ...(preview ? approvalPreviewConfirmation(preview, message) : undefined),
        });
        if (reason === null) return false;
        const response = await unlinkGovernedApplicationConnectorAccountRecipient(
          cleanPersonId,
          accountId,
          businessApplicationId,
          connectorId,
          reason.trim(),
        );
        notifySuccess(response.task ? governedModelTaskFeedback(response.task)
          : response.retirement?.message ?? 'Se procesó el retiro de destinatarios de la Cuenta.');
        await invalidateQueries();
        return true;
      } catch (err) {
        void sataxisAlert(
          err instanceof Error ? err.message : 'No se pudo desvincular el conector.',
          { title: 'Error de desvinculación', tone: 'danger' },
        );
        return false;
      } finally {
        setIsBusy(false);
      }
    },
    [cleanPersonId, invalidateQueries, notifySuccess, unlinkPolicy],
  );

  return {
    isBusy,
    pendingLifecycle,
    createAccount,
    updateAccount,
    saveAccountChanges,
    previewAccountChanges,
    previewAddConnector,
    toggleLifecycle,
    deleteAccount,
    addConnector,
    synchronizeRecipient,
    synchronizeAllRecipients,
    unlinkRecipient,
  };
}

export default usePersonAccountMutations;
