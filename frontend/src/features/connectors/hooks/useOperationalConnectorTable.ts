import { useQuery } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { governedOperationArrayQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import { governedOperationFallbackInterval } from '@/shared/governed-operations/governedOperationFallback';
import type { GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';
import { loadOperationalConnectorCatalog, loadOperationalConnectorRecords } from '../connectorCatalogRepository';
import type { Connector, TechnicalConnection } from '../connectorTypes';

export function useOperationalConnectorTable<T extends Connector | TechnicalConnection>(resource: 'connectors' | 'technicalconnections', operations: GovernedOperationSummary[]) {
  const domain = resource === 'connectors' ? DOMAIN_QUERIES.connectors : DOMAIN_QUERIES.technicalConnections;
  const query = useQuery({
    ...domain.table,
    queryKey: [...domain.keys.table, 'operational-catalog'],
    queryFn: ({ signal }) => loadOperationalConnectorCatalog<T>(resource, signal),
    meta: governedOperationArrayQueryMeta<T>(
      resource === 'connectors' ? 'Connector' : 'TechnicalConnection',
      ids => loadOperationalConnectorRecords<T>(resource, ids),
    ),
    refetchOnMount: true,
    refetchOnWindowFocus: false,
    refetchInterval: governedOperationFallbackInterval(operations),
    refetchIntervalInBackground: false,
  });
  return query;
}
