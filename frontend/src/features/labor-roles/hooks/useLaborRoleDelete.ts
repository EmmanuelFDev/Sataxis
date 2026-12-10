import { useCallback } from 'react';
import { useMutation } from '@tanstack/react-query';
import type { ActionExecutionMode } from '@/features/access-approval-policy/domain/accessApprovalPolicyTypes';
import { useGovernedOperationToast } from '@/shared/governed-operations/GovernedOperationToastProvider';
import { useInvalidateDomain } from '@/shared/hooks/useInvalidateDomain';
import { deleteLaborRole } from '../api/laborRolesRepository';
import type { LaborRoleListItem } from '../domain/laborRoleTypes';

export interface UseLaborRoleDeleteOptions {
  mode: ActionExecutionMode | undefined;
  onDeleted?: (item: LaborRoleListItem) => void;
}

export function useLaborRoleDelete({
  mode,
  onDeleted,
}: UseLaborRoleDeleteOptions) {
  const invalidateDomain = useInvalidateDomain();
  const { runTrackedOperation } = useGovernedOperationToast();
  const mutation = useMutation({ mutationFn: ({ item, reason }: { item: LaborRoleListItem; reason: string | null }) => deleteLaborRole(item.id, reason) });

  const handleDelete = useCallback(
    async (item: LaborRoleListItem, reason: string | null): Promise<boolean> => {
      if (!mode || item.deletionPending) return false;

      try {
        const result = await runTrackedOperation(
          mutation.mutateAsync({ item, reason }),
          {
            kind: 'laborRole',
            action: 'delete',
            entityId: String(item.id),
            itemLabel: item.name,
            errorTitle: 'Error al eliminar el rol laboral',
          },
        );

        if (result === false) return false;
        await invalidateDomain('laborRoles');
        onDeleted?.(item);
        return true;
      } catch {
        return false;
      }
    },
    [invalidateDomain, mode, mutation, onDeleted, runTrackedOperation],
  );

  return {
    handleDelete,
    isDeleting: mutation.isPending,
    pendingId: mutation.isPending ? mutation.variables?.item.id ?? null : null,
  };
}
