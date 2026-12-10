import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { hasActiveGovernedOperationWork } from '@/shared/governed-operations/governedOperationSchema';
import { useAgileStatusMutation } from '../../shared/hooks/useAgileStatusMutation';
import { getAgileRole, updateAgileRole } from '../api/agileRolesRepository';
import type { AgileRoleSummary } from '../domain/agileRole.types';

const queryKeys = [
  DOMAIN_QUERIES.agileRoles.keys.domain,
  DOMAIN_QUERIES.agileRoleConfigurations.keys.domain,
  DOMAIN_QUERIES.agileStructures.keys.domain,
];

export function useAgileRoleStatusMutation() {
  return useAgileStatusMutation<AgileRoleSummary>({
    entityType: 'AgileRole',
    label: item => `Rol Agile “${item.name}”`,
    queryKeys,
    changeStatus: async (item, status, reason) => {
      const current = await getAgileRole(item.id);
      if (current.status !== item.status || current.governedOperations.some(hasActiveGovernedOperationWork)) {
        throw new Error('El Rol Agile cambió o tiene una operación pendiente. Actualice el listado.');
      }
      return updateAgileRole(item.id, {
        rowVersion: current.rowVersion,
        operationReason: reason,
        changes: { status },
      });
    },
  });
}
