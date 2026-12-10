import { useCallback } from 'react';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { getApiErrorDisplayMessage } from '@/services/api';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useGovernancePolicyRefresh } from '@/shared/governed-operations/useGovernancePolicyRefresh';
import {
  extractGovernedResultMetadata,
  useGovernedOperationToast,
} from '@/shared/governed-operations/GovernedOperationToastProvider';
import {
  createAccessGovernancePolicy,
  setAccessGovernancePolicyStatus,
  updateAccessGovernancePolicy,
} from '../api/accessGovernancePoliciesRepository';
import {
  isGlobalAccessGovernancePolicy,
  type AccessGovernancePolicy,
  type AccessGovernancePolicyDraft,
} from '../domain/accessGovernancePolicyModel';

interface SaveVariables {
  draft: AccessGovernancePolicyDraft;
  original?: AccessGovernancePolicy;
}

interface SaveResult {
  policy: AccessGovernancePolicy;
  changed: boolean;
}

export function useAccessGovernancePolicySave() {
  const queryClient = useQueryClient();
  const refresh = useGovernancePolicyRefresh();
  const { runTrackedOperation } = useGovernedOperationToast();
  const mutation = useMutation<SaveResult, unknown, SaveVariables>({
    mutationFn: async ({ draft, original }) => {
      const configuration = original
        ? await updateAccessGovernancePolicy(original, draft)
        : { policy: await createAccessGovernancePolicy(draft), changed: true as const };
      if (configuration.policy.governedTask || configuration.policy.status === draft.status) return configuration;

      let policy: AccessGovernancePolicy;
      try {
        policy = await setAccessGovernancePolicyStatus(
          configuration.policy,
          draft.status,
          draft.status === 'Active' && isGlobalAccessGovernancePolicy(draft),
          draft.operationReason?.trim() || null,
        );
      } catch (error) {
        if (!configuration.changed) throw error;
        throw new Error(`La configuración se guardó, pero la política quedó inactiva. ${getApiErrorDisplayMessage(error)}`);
      }
      return { policy, changed: true };
    },
  });

  const savePolicy = useCallback(async (
    draft: AccessGovernancePolicyDraft,
    original?: AccessGovernancePolicy,
  ) => {
    const result = await runTrackedOperation(
      mutation.mutateAsync({ draft, original }),
      {
        kind: 'accessGovernancePolicy',
        action: original ? 'update' : 'create',
        entityId: original ? String(original.id) : null,
        itemLabel: draft.name.trim() || original?.name,
        errorTitle: original
          ? 'No se pudo guardar la política de gobierno'
          : 'No se pudo crear la política de gobierno',
        resolveResult: (response) => extractGovernedResultMetadata(response.policy, original ? String(original.id) : null),
      },
    );
    if (result === false) {
      await refresh();
      throw new Error('No se pudieron guardar los cambios de la política.');
    }
    if (!result.changed) return result.policy;
    queryClient.setQueryData(DOMAIN_QUERIES.accessGovernancePolicies.keys.item(result.policy.id), result.policy);
    await refresh();
    return result.policy;
  }, [mutation, queryClient, refresh, runTrackedOperation]);

  return { savePolicy, isSaving: mutation.isPending };
}
