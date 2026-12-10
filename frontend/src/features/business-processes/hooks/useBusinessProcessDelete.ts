import { useCallback, useState } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import { api, type DeleteExecutionResult } from '@/services/api';
import type { ActionExecutionMode } from '@/features/access-approval-policy/domain/accessApprovalPolicyTypes';
import { useGovernedOperationToast } from '@/shared/governed-operations/GovernedOperationToastProvider';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import type { BusinessProcessItem } from '../types/businessProcess.types';

export function useBusinessProcessDelete(mode: ActionExecutionMode | undefined) {
  const [isDeleting, setIsDeleting] = useState(false);
  const queryClient = useQueryClient();
  const { runTrackedOperation } = useGovernedOperationToast();

  const handleDelete = useCallback(async (item: BusinessProcessItem, reason: string | null) => {
    if (!mode) return false;
    setIsDeleting(true);
    try {
      const result = await runTrackedOperation(
        api.raw<DeleteExecutionResult>(`/api/businessprocesses/${item.id}`, {
          method: 'DELETE', body: JSON.stringify({ operationReason: reason }),
        }),
        {
          kind: 'businessProcess',
          action: 'delete',
          entityId: String(item.id),
          itemLabel: item.name,
          errorTitle: 'Error al eliminar el proceso de negocio',
        },
      );
      if (result === false) return false;
      await queryClient.invalidateQueries({
        queryKey: DOMAIN_QUERIES.businessProcesses.keys.domain,
        refetchType: 'active',
      });
      return true;
    } catch {
      return false;
    } finally {
      setIsDeleting(false);
    }
  }, [mode, queryClient, runTrackedOperation]);

  return { handleDelete, isDeleting };
}
