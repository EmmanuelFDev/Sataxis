import { useResourcePermission } from '@/features/auth/AuthContext';
import { useActionExecutionPolicy } from '@/features/access-approval-policy/hooks/useActionExecutionPolicy';
import { catalogApprovalMessage } from '@/shared/governed-operations/approvalPreview';
import { combineOperationReasonPolicies, confirmOperationReason } from '@/shared/governed-operations/confirmOperationReason';
import { hasActiveGovernedEntityWork } from '@/shared/governed-operations/governedEntityState';
import { useGovernedOperationToast } from '@/shared/governed-operations/GovernedOperationToastProvider';
import { useInvalidateDomain } from '@/shared/hooks/useInvalidateDomain';
import { useToastNotification } from '@/shared/hooks/useToastNotification';
import { useMutation } from '@tanstack/react-query';
import { useCallback } from 'react';
import { deletePerson, loadPersonLifecycleImpact, type PersonLinkedUserAction } from '../../api/peopleRepository';
import type { Person } from '../../domain/types/personTypes';
import { choosePersonLinkedUserAction, linkedUserPermissionMessage, personLifecycleWarning } from '../domain/personLifecycleConfirmation';
import { formatPersonFullName } from '../domain/personPresentation';

export interface UsePersonDeleteOptions {
  onDeleted?: (item: Person) => void;
}

export function usePersonDelete({
  onDeleted,
}: UsePersonDeleteOptions) {
  const canReadUser = useResourcePermission('SysUser.Read');
  const canDeactivateUser = useResourcePermission('SysUser.Deactivate');
  const canDeleteUser = useResourcePermission('SysUser.Delete');
  const invalidateDomain = useInvalidateDomain();
  const { notifyError } = useToastNotification();
  const { runTrackedOperation } = useGovernedOperationToast();
  const mutation = useMutation({ mutationFn: deletePerson });
  const policy = useActionExecutionPolicy({ entityType: 'Person', operationType: 'Delete' });
  const deactivateUserPolicy = useActionExecutionPolicy({ entityType: 'SysUser', operationType: 'Deactivate' });
  const deleteUserPolicy = useActionExecutionPolicy({ entityType: 'SysUser', operationType: 'Delete' });
  const deleteAccountPolicy = useActionExecutionPolicy({ entityType: 'Account', operationType: 'Delete' });
  const deactivateAccountPolicy = useActionExecutionPolicy({ entityType: 'Account', operationType: 'Deactivate' });

  const handleDelete = useCallback(
    async (item: Person): Promise<boolean> => {
      if (!policy.isReady || !policy.mode || !policy.operationReasonMode
        || item.deletionPending || hasActiveGovernedEntityWork(item)) return false;

      const personDisplayName = formatPersonFullName(item);

      let operationReason: string | null;
      let linkedUserAction: PersonLinkedUserAction | undefined;
      try {
        const impact = await loadPersonLifecycleImpact(item.id);
        if (impact.user) {
          if (impact.user.isActive && !(canReadUser && (canDeactivateUser || canDeleteUser))) {
            notifyError(linkedUserPermissionMessage);
            return false;
          }
          const choice = await choosePersonLinkedUserAction(impact.user, canReadUser && canDeactivateUser, canReadUser && canDeleteUser);
          if (!choice) return false;
          linkedUserAction = choice;
        }

        const message = await catalogApprovalMessage(
          Boolean(policy.requiredApprovalCount),
          'Person',
          item.id,
          'Delete',
          [
            `¿Confirma la eliminación de la identidad "${personDisplayName}"?`,
            'Se finalizarán sus puestos y Roles Laborales adicionales y se retirarán sus asignaciones Agile. Las asignaciones futuras se cancelarán y se conservará la historia.',
            impact.deletion.accounts > 0
              ? `La eliminación incluye ${impact.deletion.accounts} Cuenta(s) y sus receptores. Se aplicarán también las aprobaciones de Cuentas y accesos que correspondan. La Identidad permanecerá visible mientras se completan las revocaciones y su verificación.` : '',
            personLifecycleWarning(impact, linkedUserAction),
          ].filter(Boolean).join('\n\n'),
        );

        const includedPolicies = [policy];
        if (linkedUserAction === 'Delete' || impact.user?.isActive)
          includedPolicies.push(linkedUserAction === 'Delete' ? deleteUserPolicy : deactivateUserPolicy);
        if (impact.deletion.accounts > 0) includedPolicies.push(deleteAccountPolicy);
        if (impact.deletion.deactivatesAccounts) includedPolicies.push(deactivateAccountPolicy);
        const reasonPolicy = combineOperationReasonPolicies(includedPolicies);
        if (!reasonPolicy) return false;

        operationReason = await confirmOperationReason('edit', reasonPolicy, '', () => { }, {
          title: 'Eliminar identidad',
          message,
          confirmLabel: 'Eliminar',
        });
      } catch (error) {
        notifyError(error, 'No se pudieron consultar los aprobadores de la baja.');
        return false;
      }

      if (operationReason === null) return false;

      try {
        const result = await runTrackedOperation(
          mutation.mutateAsync({ id: item.id, operationReason, linkedUserAction }),
          {
            kind: 'person',
            action: 'delete',
            itemLabel: personDisplayName,
            errorTitle: 'Error al eliminar la identidad',
            resolveResult: (response) => {
              const record = response && typeof response === 'object' ? (response as Record<string, unknown>) : null;
              const deleted = record?.deleted === true || record?.Deleted === true;
              if (deleted) return { entityId: String(item.id), taskId: null };
              const dispatch = (record?.workerDispatch ?? record?.WorkerDispatch) as Record<string, unknown> | undefined;
              const rawTaskId = record?.id ?? record?.Id ?? record?.taskId ?? record?.TaskId;
              const rawStatus = dispatch?.status ?? dispatch?.Status ?? record?.status ?? record?.Status;
              return {
                entityId: String(item.id),
                taskId: typeof rawTaskId === 'string' && rawTaskId.trim() ? rawTaskId : null,
                initialStatus: typeof rawStatus === 'string' && rawStatus.trim() ? rawStatus : null,
              };
            },
          },
        );

        if (result === false) return false;
        await invalidateDomain('persons');
        onDeleted?.(item);
        return true;
      } catch {
        return false;
      }
    },
    [deactivateAccountPolicy, deleteAccountPolicy, deactivateUserPolicy, deleteUserPolicy, invalidateDomain,
      canReadUser, canDeactivateUser, canDeleteUser, mutation, notifyError, onDeleted, policy, runTrackedOperation],
  );

  return {
    handleDelete,
    isDeleting: mutation.isPending,
    pendingId: mutation.isPending ? mutation.variables?.id ?? null : null,
  };
}
