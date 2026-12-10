import { useCallback } from 'react';
import { useMutation } from '@tanstack/react-query';
import { useGovernancePolicyRefresh } from '@/shared/governed-operations/useGovernancePolicyRefresh';
import { useGovernedOperationToast } from '@/shared/governed-operations/GovernedOperationToastProvider';
import {
  createActionGovernancePolicy,
  updateActionGovernancePolicy,
} from '../api/accessApprovalPolicyRepository';
import type {
  ActionGovernancePolicy,
  SaveActionGovernancePolicyRequest,
} from '../domain/accessApprovalPolicyTypes';

interface SaveVariables {
  request: SaveActionGovernancePolicyRequest;
  original?: ActionGovernancePolicy;
}

export function useAccessApprovalPolicySave() {
  const refresh = useGovernancePolicyRefresh();
  const { runTrackedOperation } = useGovernedOperationToast();
  const mutation = useMutation({
    mutationFn: ({ request, original }: SaveVariables) => original
      ? updateActionGovernancePolicy(original, request)
      : createActionGovernancePolicy(request),
  });

  const savePolicy = useCallback(async (
    request: SaveActionGovernancePolicyRequest,
    original?: ActionGovernancePolicy,
  ): Promise<boolean> => {
    try {
      const result = await runTrackedOperation(
        mutation.mutateAsync({ request, original }),
        {
          kind: 'actionGovernancePolicy',
          action: original ? 'update' : 'create',
          entityId: original ? String(original.id) : null,
          itemLabel: request.name.trim() || original?.name,
          errorTitle: original
            ? 'No se pudo guardar la política de aprobación'
            : 'No se pudo crear la política de aprobación',
        },
      );
      if (result === false) return false;
      await refresh();
      return true;
    } catch {
      return false;
    }
  }, [mutation, refresh, runTrackedOperation]);

  return { savePolicy, isSaving: mutation.isPending };
}
