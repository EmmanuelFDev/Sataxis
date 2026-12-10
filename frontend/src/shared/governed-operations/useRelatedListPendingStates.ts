import { useQuery } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { governedOperationFallbackInterval } from './governedOperationFallback';
import { governedEntityStatesQueryMeta } from './governedOperationQuery';
import { visibleEntityOperations } from './governedEntityState';
import { loadGovernedEntityStates } from './loadGovernedEntityStates';

const domains = { PersonOrganizationalAssignment: DOMAIN_QUERIES.persons, OrganizationUnitPosition: DOMAIN_QUERIES.organizationUnitPositions,
  ActionGovernancePolicy: DOMAIN_QUERIES.actionGovernancePolicies, AccessGovernancePolicy: DOMAIN_QUERIES.accessGovernancePolicies,
  TechnicalRole: DOMAIN_QUERIES.technicalRoles, TechnicalPermission: DOMAIN_QUERIES.technicalPermissions };

/** Metadata por lote para las filas de una lista relacionada, sin cambiar su selección ni paginación. */
export function useRelatedListPendingStates(entityType: keyof typeof domains, ids: readonly string[], enabled: boolean) {
  const requested = [...new Set(ids)].sort();
  const domain = domains[entityType];
  const query = useQuery({
    queryKey: [...domain.keys.list, 'pending-states', entityType, requested],
    queryFn: async ({ signal }) => ({ entityType, states: await loadGovernedEntityStates(entityType, requested, signal) }),
    enabled: enabled && requested.length > 0,
    staleTime: domain.list.staleTime,
    gcTime: domain.list.gcTime,
    meta: governedEntityStatesQueryMeta(entityType),
    refetchOnMount: true,
    refetchInterval: current => governedOperationFallbackInterval(current.state.data?.states.flatMap(visibleEntityOperations)),
    refetchIntervalInBackground: false,
    placeholderData: previous => previous?.entityType === entityType ? previous : undefined,
  });
  return { query, byId: new Map(query.data?.states.map(state => [state.entityId, visibleEntityOperations(state)])),
    statesById: new Map(query.data?.states.map(state => [state.entityId, state])) };
}
