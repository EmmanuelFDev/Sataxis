import { useQuery } from '@tanstack/react-query';
import { api } from '@/services/api';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import type { ConnectorMechanism } from '../connectorMechanisms';
import type { ConnectorOperationConfiguration } from '../connectorTypes';

export type ConnectorCapabilities = {
  connectorType: string; hasProductiveExecutor: boolean; supportedActions: string[];
  accountSource: string; mechanisms: ConnectorMechanism[];
  operationDefaults: ConnectorOperationConfiguration[];
};

export function useConnectorCapabilities(id: string | null | undefined) {
  return useQuery({
    queryKey: DOMAIN_QUERIES.connectors.keys.capabilities(id || ''),
    queryFn: ({ signal }) => api.raw<ConnectorCapabilities>(`/api/connectors/${id}/technicalcapabilities`, { signal: signal }),
    enabled: Boolean(id), ...DOMAIN_QUERIES.connectors.item,
  });
}
