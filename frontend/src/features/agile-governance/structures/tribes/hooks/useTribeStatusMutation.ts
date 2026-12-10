import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { hasActiveGovernedOperationWork } from '@/shared/governed-operations/governedOperationSchema';
import { useAgileStatusMutation } from '../../../shared/hooks/useAgileStatusMutation';
import { getTribe, updateTribe } from '../api/tribesRepository';
import type { TribeSummary } from '../domain/tribe.types';

const queryKeys = [
  DOMAIN_QUERIES.agileStructures.keys.domain,
  DOMAIN_QUERIES.agileRoleConfigurations.keys.domain,
];

export function useTribeStatusMutation() {
  return useAgileStatusMutation<TribeSummary>({
    entityType: 'AgileTribe',
    label: item => `Tribe “${item.name}”`,
    queryKeys,
    changeStatus: async (item, status, reason) => {
      const current = await getTribe(item.id);
      if (current.status !== item.status || current.governedOperations.some(hasActiveGovernedOperationWork)) {
        throw new Error('La estructura cambió o tiene una operación pendiente. Actualice el listado.');
      }
      return updateTribe(current, {
        rowVersion: current.rowVersion,
        operationReason: reason,
        changes: { status },
      });
    },
  });
}
