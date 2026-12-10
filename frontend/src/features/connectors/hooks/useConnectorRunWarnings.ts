import { useQuery } from '@tanstack/react-query';
import { api } from '@/services/api';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import type { ConnectorRunWarning } from '../connectorTypes';

export function useConnectorRunWarnings(runId: string, enabled = true) {
  return useQuery({
    ...DOMAIN_QUERIES.connectorRunWarnings.item,
    queryKey: DOMAIN_QUERIES.connectorRunWarnings.keys.item(runId),
    enabled: Boolean(runId) && enabled,
    queryFn: ({ signal }) => api.raw<ConnectorRunWarning[]>(
      `/api/connectorruns/${encodeURIComponent(runId)}/warnings`, { signal: signal }
    ),
  });
}
