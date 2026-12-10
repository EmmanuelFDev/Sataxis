import { useQuery } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { governedEntityStateArrayQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import { governedOperationFallbackInterval } from '@/shared/governed-operations/governedOperationFallback';
import { readTechnicalCatalogStates, type TechnicalCatalogResource } from '../api/technicalCatalogTableRepository';

export function useScopedTechnicalCatalogStates(resource: TechnicalCatalogResource, ids: readonly string[]) {
  const domain = resource === 'connectors' ? DOMAIN_QUERIES.connectors : DOMAIN_QUERIES.technicalConnections;
  const selected = [...new Set(ids.filter(Boolean))].sort();
  return useQuery({
    queryKey: [...domain.keys.governedStates, 'scoped', selected],
    queryFn: ({ signal }) => readTechnicalCatalogStates(resource, selected, signal), enabled: selected.length > 0,
    staleTime: 0, gcTime: domain.item.gcTime,
    meta: governedEntityStateArrayQueryMeta(resource === 'connectors' ? 'Connector' : 'TechnicalConnection'),
    refetchOnMount: true,
    refetchInterval: query => governedOperationFallbackInterval(query.state.data?.flatMap(item => item.pendingOperations ?? item.governedOperations)),
    refetchIntervalInBackground: false,
  });
}
