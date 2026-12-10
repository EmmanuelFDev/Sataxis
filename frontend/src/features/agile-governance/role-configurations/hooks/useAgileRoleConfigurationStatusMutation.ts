import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useAgileStatusMutation } from '../../shared/hooks/useAgileStatusMutation';
import { patchAgileRoleConfiguration } from '../api/agileRoleConfigurationsRepository';
import type { AgileRoleConfigurationSummary } from '../domain/agileRoleConfiguration.types';

const queryKeys = [
  DOMAIN_QUERIES.agileRoleConfigurations.keys.domain,
  DOMAIN_QUERIES.agileRoles.keys.domain,
  DOMAIN_QUERIES.agileStructures.keys.domain,
];

export function useAgileRoleConfigurationStatusMutation() {
  return useAgileStatusMutation<AgileRoleConfigurationSummary>({
    entityType: 'AgileRole',
    activateOperation: 'ActivateStructureRole',
    deactivateOperation: 'DeactivateStructureRole',
    label: item => `la configuración de “${item.agileRoleName}” en “${item.structureName}”`,
    queryKeys,
    changeStatus: (item, status, reason) => patchAgileRoleConfiguration(item.id, {
      rowVersion: item.rowVersion,
      operationReason: reason,
      changes: { status },
    }),
  });
}
