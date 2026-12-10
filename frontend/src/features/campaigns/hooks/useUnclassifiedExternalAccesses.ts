import { useQuery } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '../../../shared/constants/queryKeys';
import { api } from '../../../services/api';
import type { UnclassifiedExternalAccessPage } from '../domain/campaignTypes';

export function useUnclassifiedExternalAccesses(runId: string, connectorId: string, page: number, pageSize: number, enabled: boolean,
  personId = '', nodeKey = '') {
  return useQuery({
    ...DOMAIN_QUERIES.certificationCampaignRuns.unclassifiedAccesses,
    queryKey: DOMAIN_QUERIES.certificationCampaignRuns.keys.unclassifiedAccesses(runId, connectorId, page, pageSize, personId, nodeKey),
    queryFn: ({ signal }) => {
      const query = new URLSearchParams({ page: String(page), pageSize: String(pageSize) });
      if (connectorId) query.set('connectorId', connectorId);
      if (personId) query.set('personId', personId);
      if (nodeKey) query.set('nodeKey', nodeKey);
      return api.raw<UnclassifiedExternalAccessPage>(
        `/api/certificationcampaigns/runs/${encodeURIComponent(runId)}/unclassifiedaccesses?${query}`, { signal: signal });
    },
    enabled: enabled && runId.length > 0
  });
}
