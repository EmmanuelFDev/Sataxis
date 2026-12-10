import { useQuery } from '@tanstack/react-query';
import type { EntityId } from '@/shared/entityId';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { governedOperationFallbackInterval } from './governedOperationFallback';
import { visibleEntityOperations } from './governedEntityState';
import { governedEntityStateQueryMeta } from './governedOperationQuery';
import type { GovernedOperationSummary } from './governedOperationSchema';
import { getGovernedResourceState } from './governedResourceStateRepository';
import type { GovernedResourceType } from './governedResourceState.types';

export function useGovernedResourceState({
  entityType,
  entityId,
  initialOperations = [],
  enabled = true,
}: {
  entityType: GovernedResourceType;
  entityId: EntityId;
  initialOperations?: readonly GovernedOperationSummary[];
  enabled?: boolean;
}) {
  const query = useQuery({
    queryKey: DOMAIN_QUERIES.governedResourceStates.keys.item(entityType, entityId),
    queryFn: ({ signal }) => getGovernedResourceState(entityType, entityId, signal),
    enabled: enabled && Boolean(entityId),
    staleTime: DOMAIN_QUERIES.governedResourceStates.item.staleTime,
    gcTime: DOMAIN_QUERIES.governedResourceStates.item.gcTime,
    meta: governedEntityStateQueryMeta(entityType),
    refetchOnMount: true,
    refetchInterval: currentQuery => governedOperationFallbackInterval(
      visibleEntityOperations(currentQuery.state.data),
    ),
    refetchIntervalInBackground: false,
  });

  return {
    ...query,
    data: query.data ?? {
      entityId,
      isDeleted: false,
      governedOperations: [...initialOperations],
    },
  };
}
