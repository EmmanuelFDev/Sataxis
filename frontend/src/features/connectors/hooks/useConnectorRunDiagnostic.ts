import { useQuery } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { findConnectorRunDiagnostic } from '../api/connectorRunDiagnosticRepository';

export function useConnectorRunDiagnostic(runId: string, enabled = true) {
  return useQuery({
    ...DOMAIN_QUERIES.connectorRunLogs.item,
    queryKey: DOMAIN_QUERIES.connectorRunLogs.keys.item(runId),
    enabled: Boolean(runId) && enabled,
    queryFn: ({ signal }) => findConnectorRunDiagnostic(runId, signal),
  });
}
