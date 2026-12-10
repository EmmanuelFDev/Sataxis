import { useRef } from 'react';
import { useQuery } from '@tanstack/react-query';
import type { EntityId } from '@/shared/entityId';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { visibleEntityOperations } from '@/shared/governed-operations/governedEntityState';
import { governedOperationCollectionQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import { governedOperationFallbackInterval } from '@/shared/governed-operations/governedOperationFallback';
import type { CertificationCampaignRunHeaderDto, CertificationCampaignRunSummaryDto } from '../domain/certificationExecution.types';
import { certificationExecutionsApi } from '../services/certificationExecutionsApi';
import { isTerminalCertificationRun, useCertificationRunQuery } from './useCertificationRunQuery';

export function useCertificationRunHeaderQuery(runId: EntityId) {
  const live = useCertificationRunQuery(runId, { includeDetail: false });
  const query = useQuery({
    ...DOMAIN_QUERIES.certificationCampaignRuns.item,
    queryKey: DOMAIN_QUERIES.certificationCampaignRuns.keys.header(runId),
    queryFn: ({ signal }) => certificationExecutionsApi.fetchRunHeader(runId, signal),
    enabled: live.isTerminal,
    gcTime: 0,
    staleTime: 0,
    refetchOnMount: 'always',
    meta: governedOperationCollectionQueryMeta<CertificationCampaignRunHeaderDto, CertificationCampaignRunSummaryDto>(
      'CertificationCampaignRun', data => [data.run],
      (data, runs) => ({ ...data, run: runs[0] ?? data.run }), 'item',
    ),
    refetchInterval: state => governedOperationFallbackInterval(visibleEntityOperations(state.state.data?.run)),
    refetchIntervalInBackground: false,
  });
  const confirmed = useRef({ runId, ready: false });
  if (confirmed.current.runId !== runId) confirmed.current = { runId, ready: false };
  if (query.isFetchedAfterMount && query.isSuccess && !query.isRefetchError && !query.isFetching)
    confirmed.current.ready = true;
  const header = live.isTerminal && confirmed.current.ready ? query.data ?? null : null;
  return {
    header,
    run: header?.run ?? live.run,
    progress: live.progress,
    isTerminal: live.isTerminal,
    loading: live.loading || live.isTerminal && !header && !query.error,
    error: live.error ?? query.error,
    isFetching: live.isFetching || query.isFetching,
    refetch: async () => {
      const result = await live.refetch();
      if (isTerminalCertificationRun(result.data?.run.status) && result.data?.progress?.isTerminal !== false)
        await query.refetch();
      return result;
    },
  };
}
