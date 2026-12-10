import { invalidateOrganizationCatalogs } from '@/shared/utils/invalidateOrganizationCatalogs';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import type { EntityId } from '@/shared/entityId';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useToastNotification } from '@/shared/hooks/useToastNotification';
import { removeGovernedLaborRoleAssignment } from '../../api/identityGovernanceRepository';
import { useActionExecutionPolicy } from '@/features/access-approval-policy/hooks/useActionExecutionPolicy';
import { confirmOperationReason } from '@/shared/governed-operations/confirmOperationReason';

/**
 * Hook autónomo para desasignar / revocar un rol laboral de una Persona (CQS / SRP).
 * Gestiona la mutación de baja, notificación de éxito/error e invalidaciones quirúrgicas.
 */
export function useRemovePersonLaborRole(personId: EntityId | null | undefined) {
  const queryClient = useQueryClient();
  const { notifyPromise } = useToastNotification();
  const policy = useActionExecutionPolicy({ entityType: 'Person', operationType: 'RemoveAdditionalLaborRole' });

  const mutation = useMutation({
    mutationFn: ({ assignmentId, operationReason }: { assignmentId: EntityId; operationReason: string | null }) =>
      removeGovernedLaborRoleAssignment(assignmentId, operationReason),
  });

  const removeLaborRole = async (assignmentId: EntityId) => {
    const targetPersonId = personId;
    if (!assignmentId) return false;
    if (!policy.isReady || !policy.operationReasonMode) return false;
    const operationReason = await confirmOperationReason('edit', {
      mode: policy.operationReasonMode,
      requiredByApproval: policy.operationReasonRequiredByApproval === true,
    }, '', () => {}, { title: 'Quitar Rol Laboral', message: '¿Quitar este Rol Laboral de la Identidad?', confirmLabel: 'Quitar' });
    if (operationReason === null) return false;

    const result = await notifyPromise(mutation.mutateAsync({ assignmentId, operationReason }), {
      loading: 'Quitando rol laboral…',
      success: (res: any) => {
        const ops = Array.isArray(res?.operations)
          ? res.operations.length
          : (typeof res?.operationsCount === 'number' ? res.operationsCount : 0);
        const msg = res?.message ? String(res.message) : 'Rol laboral quitado de la identidad.';
        return ops > 0 ? `${msg} Operaciones técnicas: ${ops}.` : msg;
      },
      errorMessage: 'Error al quitar el rol laboral',
    });

    if (result !== false) {
      if (targetPersonId) {
        void queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.persons.keys.laborRoles(targetPersonId) });
        void queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.persons.keys.accounts(targetPersonId) });
        void queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.persons.keys.accessSummary(targetPersonId) });
        void queryClient.invalidateQueries({ queryKey: ['person-access', targetPersonId] });
        void queryClient.invalidateQueries({ queryKey: ['person-effective-access', targetPersonId] });
      }
      void queryClient.invalidateQueries({ queryKey: ['access-change-tasks'] });
      void queryClient.invalidateQueries({ queryKey: ['worker-tasks'] });
      await invalidateOrganizationCatalogs(queryClient, ['persons', 'laborRoles', 'technicalRoles', 'technicalPermissions']);
      return result;
    }

    return false;
  };

  return {
    removeLaborRole,
    isRemoving: mutation.isPending,
  };
}

export default useRemovePersonLaborRole;
