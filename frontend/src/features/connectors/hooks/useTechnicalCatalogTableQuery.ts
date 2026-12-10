import { useQuery } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { governedOperationPagedRefreshQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import { governedOperationFallbackInterval } from '@/shared/governed-operations/governedOperationFallback';
import { listTechnicalCatalogTable, type TechnicalCatalogResource, type TechnicalCatalogTableItem, type TechnicalCatalogTablePage, type TechnicalCatalogTableParameters } from '../api/technicalCatalogTableRepository';

export function useTechnicalCatalogTableQuery(resource: TechnicalCatalogResource, parameters: TechnicalCatalogTableParameters) {
  const domain = resource === 'connectors' ? DOMAIN_QUERIES.connectors : DOMAIN_QUERIES.technicalConnections;
  return useQuery({
    ...domain.table,
    queryKey: [...domain.keys.table, 'paged-operational-table', parameters],
    queryFn: ({ signal }) => listTechnicalCatalogTable(resource, parameters, signal),
    meta: governedOperationPagedRefreshQueryMeta<TechnicalCatalogTableItem, TechnicalCatalogTablePage>(
      resource === 'connectors' ? 'Connector' : 'TechnicalConnection'),
    refetchOnMount: true,
    refetchOnWindowFocus: false,
    refetchInterval: query => governedOperationFallbackInterval(query.state.data?.items.flatMap(item => item.pendingOperations ?? item.governedOperations)),
    refetchIntervalInBackground: false,
  });
}
