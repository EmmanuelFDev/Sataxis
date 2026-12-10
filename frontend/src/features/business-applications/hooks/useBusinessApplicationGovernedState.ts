import { visibleEntityOperations } from '@/shared/governed-operations/governedEntityState';
import { useQuery } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import {
  governedOperationFallbackInterval,
  governedOperationRefetchOnMount,
} from '@/shared/governed-operations/governedOperationFallback';
import {
  combineGovernedOperationQueryMeta,
  governedEntityStateCollectionQueryMeta,
  governedEntityStateArrayQueryMeta,
  governedOperationRefreshQueryMeta,
} from '@/shared/governed-operations/governedOperationQuery';
import type { GovernedEntityState } from '@/shared/governed-operations/governedEntityState';
import {
  loadBusinessApplicationGovernedDetailState,
  loadBusinessApplicationGovernedStates,
  type BusinessApplicationGovernedDetailState,
  type BusinessApplicationGovernedScope,
} from '../api/businessApplicationGovernedState';

export function useBusinessApplicationGovernedStates() {
  return useQuery({
    queryKey: DOMAIN_QUERIES.businessApplications.keys.governedStates,
    queryFn: loadBusinessApplicationGovernedStates,
    staleTime: 0,
    gcTime: DOMAIN_QUERIES.businessApplications.item.gcTime,
    meta: governedEntityStateArrayQueryMeta('BusinessApplication'),
    refetchOnMount: currentQuery => governedOperationRefetchOnMount(
      currentQuery.state.data?.flatMap(item => visibleEntityOperations(item)),
    ),
    refetchInterval: currentQuery => governedOperationFallbackInterval(
      currentQuery.state.data?.flatMap(item => visibleEntityOperations(item)),
    ),
    refetchIntervalInBackground: false,
  });
}

export function useBusinessApplicationGovernedDetailState(
  applicationId: string,
  scope: BusinessApplicationGovernedScope | null,
) {
  return useQuery({
    queryKey: DOMAIN_QUERIES.businessApplications.keys.governedDetail(
      applicationId,
      scope ?? 'none',
    ),
    queryFn: ({ signal }) => loadBusinessApplicationGovernedDetailState(applicationId, scope!, signal),
    enabled: Boolean(applicationId && scope),
    staleTime: 0,
    gcTime: DOMAIN_QUERIES.businessApplications.item.gcTime,
    meta: combineGovernedOperationQueryMeta(
      governedOperationRefreshQueryMeta<
        BusinessApplicationGovernedDetailState,
        GovernedEntityState & { id: string }
      >(
        ['BusinessApplicationConnector'],
        data => data.connectorLinks.map(link => ({ ...link, id: link.entityId })),
        'collection',
      ),
      governedEntityStateCollectionQueryMeta<BusinessApplicationGovernedDetailState>(
        'TechnicalRole',
        data => data.technicalRoles,
        (data, technicalRoles) => ({ ...data, technicalRoles: [...technicalRoles] }),
        'collection',
      ),
      governedEntityStateCollectionQueryMeta<BusinessApplicationGovernedDetailState>(
        'TechnicalPermission',
        data => data.technicalPermissions,
        (data, technicalPermissions) => ({ ...data, technicalPermissions: [...technicalPermissions] }),
        'collection',
      ),
    ),
    refetchOnMount: currentQuery => governedOperationRefetchOnMount(
      currentQuery.state.data
        ? [
          ...currentQuery.state.data.connectorLinks,
          ...currentQuery.state.data.technicalRoles,
          ...currentQuery.state.data.technicalPermissions,
        ].flatMap(item => visibleEntityOperations(item))
        : undefined,
    ),
    refetchInterval: currentQuery => governedOperationFallbackInterval(
      currentQuery.state.data
        ? [
          ...currentQuery.state.data.connectorLinks,
          ...currentQuery.state.data.technicalRoles,
          ...currentQuery.state.data.technicalPermissions,
        ].flatMap(item => visibleEntityOperations(item))
        : undefined,
    ),
    refetchIntervalInBackground: false,
  });
}
