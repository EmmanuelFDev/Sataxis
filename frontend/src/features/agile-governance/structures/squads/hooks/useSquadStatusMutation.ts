import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { hasActiveGovernedOperationWork } from '@/shared/governed-operations/governedOperationSchema';
import { useAgileStatusMutation } from '../../../shared/hooks/useAgileStatusMutation';
import { getSquad, updateSquad } from '../api/squadsRepository';
import type { SquadSummary } from '../domain/squad.types';

const queryKeys = [
  DOMAIN_QUERIES.agileStructures.keys.domain,
  DOMAIN_QUERIES.agileRoleConfigurations.keys.domain,
];

export function useSquadStatusMutation() {
  return useAgileStatusMutation<SquadSummary>({
    entityType: 'AgileSquad',
    label: item => `Squad “${item.name}”`,
    queryKeys,
    changeStatus: async (item, status, reason) => {
      const current = await getSquad(item.id);
      if (current.status !== item.status || current.governedOperations.some(hasActiveGovernedOperationWork)) {
        throw new Error('La estructura cambió o tiene una operación pendiente. Actualice el listado.');
      }
      return updateSquad(current, {
        rowVersion: current.rowVersion,
        operationReason: reason,
        changes: { status },
      });
    },
  });
}
