import { governedOperationArrayQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import { useQueryClient } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { loadOperationalConnectorCatalog } from '../connectorCatalogRepository';
import type { Connector, TechnicalConnection } from '../connectorTypes';

/** Mantiene separados el catálogo de administración y el selector de conexiones. */
export function useOperationalConnectorCatalog<T extends Connector | TechnicalConnection>(resource: 'connectors' | 'technicalconnections', purpose: 'table' | 'select') {
  const queryClient = useQueryClient();
  const domain = resource === 'connectors' ? DOMAIN_QUERIES.connectors : DOMAIN_QUERIES.technicalConnections;
  return async () => {
    // Se invoca al abrir, refrescar o terminar una mutación; nunca mediante polling.
    await queryClient.invalidateQueries({ queryKey: domain.keys.domain });
    return queryClient.fetchQuery({
      queryKey: [...domain.keys[purpose], 'operational-catalog'],
      queryFn: ({ signal }) => loadOperationalConnectorCatalog<T>(resource, signal),
      ...domain[purpose],
      ...(purpose === 'table' ? {
        meta: governedOperationArrayQueryMeta<T>(
          resource === 'connectors' ? 'Connector' : 'TechnicalConnection',
        ),
      } : {}),
    });
  };
}
