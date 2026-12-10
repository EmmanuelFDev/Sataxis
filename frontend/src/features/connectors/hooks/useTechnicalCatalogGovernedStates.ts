import { visibleEntityOperations } from '@/shared/governed-operations/governedEntityState';
import { useQuery } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import {
  governedOperationFallbackInterval,
  governedOperationRefetchOnMount,
} from '@/shared/governed-operations/governedOperationFallback';
import { governedEntityStateArrayQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import {
  loadTechnicalCatalogGovernedStates,
  type TechnicalCatalogGovernedKind,
} from '../governedConnectorState';

export function useTechnicalCatalogGovernedStates(kind: TechnicalCatalogGovernedKind) {
  const domain = kind === 'connectors'
    ? DOMAIN_QUERIES.connectors
    : DOMAIN_QUERIES.technicalConnections;
  return useQuery({
    queryKey: domain.keys.governedStates,
    queryFn: ({ signal }) => loadTechnicalCatalogGovernedStates(kind, signal),
    staleTime: 0,
    gcTime: domain.item.gcTime,
    meta: governedEntityStateArrayQueryMeta(
      kind === 'connectors' ? 'Connector' : 'TechnicalConnection',
    ),
    refetchOnMount: currentQuery => governedOperationRefetchOnMount(
      currentQuery.state.data?.flatMap(item => visibleEntityOperations(item)),
    ),
    refetchInterval: currentQuery => governedOperationFallbackInterval(
      currentQuery.state.data?.flatMap(item => visibleEntityOperations(item)),
    ),
    refetchIntervalInBackground: false,
  });
}
