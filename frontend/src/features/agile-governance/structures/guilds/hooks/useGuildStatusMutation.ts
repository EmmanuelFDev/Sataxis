import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { hasActiveGovernedOperationWork } from '@/shared/governed-operations/governedOperationSchema';
import { useAgileStatusMutation } from '../../../shared/hooks/useAgileStatusMutation';
import { getGuild, updateGuild } from '../api/guildsRepository';
import type { GuildSummary } from '../domain/guild.types';

const queryKeys = [
  DOMAIN_QUERIES.agileStructures.keys.domain,
  DOMAIN_QUERIES.agileRoleConfigurations.keys.domain,
];

export function useGuildStatusMutation() {
  return useAgileStatusMutation<GuildSummary>({
    entityType: 'AgileGuild',
    label: item => `Guild “${item.name}”`,
    queryKeys,
    changeStatus: async (item, status, reason) => {
      const current = await getGuild(item.id);
      if (current.status !== item.status || current.governedOperations.some(hasActiveGovernedOperationWork)) {
        throw new Error('La estructura cambió o tiene una operación pendiente. Actualice el listado.');
      }
      return updateGuild(current, {
        rowVersion: current.rowVersion,
        operationReason: reason,
        changes: { status },
      });
    },
  });
}
