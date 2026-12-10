import { useCallback } from 'react';
import { useMutation } from '@tanstack/react-query';
import type { ActionExecutionMode } from '@/features/access-approval-policy/domain/accessApprovalPolicyTypes';
import { useGovernedOperationToast } from '@/shared/governed-operations/GovernedOperationToastProvider';
import { useInvalidateDomain } from '@/shared/hooks/useInvalidateDomain';
import { deletePosition } from '../api/positionsRepository';
import type { PositionListItem } from '../domain/types/positionTypes';

export interface UsePositionDeleteOptions {
  mode: ActionExecutionMode | undefined;
  onDeleted?: (item: PositionListItem) => void;
}

export function usePositionDelete({
  mode,
  onDeleted,
}: UsePositionDeleteOptions) {
  const invalidateDomain = useInvalidateDomain();
  const { runTrackedOperation } = useGovernedOperationToast();
  const mutation = useMutation({ mutationFn: ({ item, reason }: { item: PositionListItem; reason: string | null }) => deletePosition(item.id, reason) });

  const handleDelete = useCallback(
    async (item: PositionListItem, reason: string | null): Promise<boolean> => {
      if (!mode || item.deletionPending) return false;

      try {
        const result = await runTrackedOperation(
          mutation.mutateAsync({ item, reason }),
          {
            kind: 'position',
            action: 'delete',
            entityId: String(item.id),
            itemLabel: item.name,
            errorTitle: 'Error al eliminar la posición laboral',
          },
        );

        if (result === false) return false;
        await invalidateDomain('positions');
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
