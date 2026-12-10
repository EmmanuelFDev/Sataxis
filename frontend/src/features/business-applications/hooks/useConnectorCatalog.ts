import { useQuery, useQueryClient } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useCallback, useEffect, useRef, useState } from 'react';
import type { ApplicationConnectorCatalogItem } from '../domain/applicationConnectorConfiguration';
import { loadConnectorCatalog } from '../api/businessApplicationRepository';

interface ConnectorCatalogOptions {
  setError: (message: string) => void;
}

const APPLICATION_CONNECTOR_CATALOG_QUERY_KEY = [
  ...DOMAIN_QUERIES.connectors.keys.list,
  'application-catalog',
] as const;

const EMPTY_CONNECTORS: ApplicationConnectorCatalogItem[] = [];

export function useConnectorCatalog({ setError }: ConnectorCatalogOptions) {
  const queryClient = useQueryClient();
  const [enabled, setEnabled] = useState(false);
  const lastReportedErrorAt = useRef(0);

  const query = useQuery<ApplicationConnectorCatalogItem[]>({
    queryKey: APPLICATION_CONNECTOR_CATALOG_QUERY_KEY,
    queryFn: loadConnectorCatalog,
    ...DOMAIN_QUERIES.connectors.list,
    enabled,
  });

  useEffect(() => {
    if (!query.error || query.errorUpdatedAt === lastReportedErrorAt.current) return;
    lastReportedErrorAt.current = query.errorUpdatedAt;
    setError(
      query.error instanceof Error
        ? query.error.message
        : 'No se pudo cargar el catálogo de conectores.',
    );
  }, [query.error, query.errorUpdatedAt, setError]);

  const ensureConnectors = useCallback(async (force = false) => {
    setEnabled(true);
    try {
      return await queryClient.fetchQuery({
        queryKey: APPLICATION_CONNECTOR_CATALOG_QUERY_KEY,
        queryFn: loadConnectorCatalog,
        ...DOMAIN_QUERIES.connectors.list,
        ...(force ? { staleTime: 0 } : {}),
      });
    } catch (error) {
      setError(error instanceof Error ? error.message : 'No se pudo cargar el catálogo de conectores.');
      return [];
    }
  }, [queryClient, setError]);

  return {
    connectors: query.data ?? EMPTY_CONNECTORS,
    loadingConnectors: query.isPending && query.fetchStatus === 'fetching',
    ensureConnectors,
  };
}
