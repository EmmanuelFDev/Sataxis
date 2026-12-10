import { withAgilePopulationDependencies } from '@/features/agile-governance/shared/domain/agilePopulationQueryMeta';
import { useQuery } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { governedOperationFallbackInterval } from '@/shared/governed-operations/governedOperationFallback';
import { governedOperationItemQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import { useSynchronizeGovernedEntityCache } from '@/shared/governed-operations/useSynchronizeGovernedEntityCache';
import { getTechnicalAccessCatalogItemsByIds } from '@/features/catalog/technicalAccessRepository';
import { enrichAgileRoleConfiguration } from '../domain/agileRoleConfiguration.mappers';
import type { AgileRoleConfigurationSummary } from '../domain/agileRoleConfiguration.types';
import { getAgileRoleConfiguration, resolveAgileRoleConfiguration } from '../api/agileRoleConfigurationsRepository';
import type { EntityId } from '@/shared/entityId';
import { useResourcePermission } from '@/features/auth/AuthContext';

export function useAgileRoleConfigurationDetail(
  item: AgileRoleConfigurationSummary | null | undefined,
  id: EntityId | null | undefined = item?.id,
) {
  const canReadRoles = useResourcePermission('TechnicalRole.Read');
  const canReadPermissions = useResourcePermission('TechnicalPermission.Read');
  const query = useQuery({
    queryKey: id
      ? [...DOMAIN_QUERIES.agileRoleConfigurations.keys.item(id), 'technical-composition', canReadRoles, canReadPermissions]
      : [...DOMAIN_QUERIES.agileRoleConfigurations.keys.domain, 'item', null],
    queryFn: async ({ signal }) => {
      const current = item
        ? await getAgileRoleConfiguration(item, signal)
        : await resolveAgileRoleConfiguration(id!, signal);
      if (!current) throw new Error('La configuración técnica ya no está disponible.');
      const [technicalRoles, technicalPermissions] = await Promise.all([
        canReadRoles ? getTechnicalAccessCatalogItemsByIds('technicalroles', current.technicalRoleIds, signal) : [],
        canReadPermissions ? getTechnicalAccessCatalogItemsByIds('technicalpermissions', current.technicalPermissionIds, signal) : [],
      ]);
      return enrichAgileRoleConfiguration(current, technicalRoles, technicalPermissions);
    },
    enabled: Boolean(id),
    staleTime: 0,
    gcTime: DOMAIN_QUERIES.agileRoleConfigurations.item.gcTime,
    meta: withAgilePopulationDependencies('AgileStructureRoleConfiguration', governedOperationItemQueryMeta('AgileStructureRoleConfiguration')),
    refetchOnMount: 'always',
    refetchInterval: current => governedOperationFallbackInterval(
      current.state.data?.governedOperations,
    ),
    refetchIntervalInBackground: false,
  });
  useSynchronizeGovernedEntityCache({
    detail: query.data,
    tableQueryKey: DOMAIN_QUERIES.agileRoleConfigurations.keys.table,
    enabled: query.isSuccess && query.isFetchedAfterMount && !query.isRefetchError,
    detailUpdatedAt: query.dataUpdatedAt,
  });
  useSynchronizeGovernedEntityCache({
    detail: query.data,
    tableQueryKey: DOMAIN_QUERIES.agileRoleConfigurations.keys.list,
    enabled: query.isSuccess && query.isFetchedAfterMount && !query.isRefetchError,
    detailUpdatedAt: query.dataUpdatedAt,
  });
  return query;
}
