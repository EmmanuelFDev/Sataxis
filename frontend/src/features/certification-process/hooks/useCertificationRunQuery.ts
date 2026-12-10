import { visibleEntityOperations } from '@/shared/governed-operations/governedEntityState';
import { governedOperationCollectionQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import { governedOperationFallbackInterval } from '@/shared/governed-operations/governedOperationFallback';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { useEffect, useMemo, useRef, useState } from 'react';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import type { EntityId } from '@/shared/entityId';
import {
  useExecutionQueueRealtime,
} from '@/shared/governed-operations/ExecutionQueueRealtimeProvider';
import { certificationExecutionsApi } from '../services/certificationExecutionsApi';
import {
  certificationProgressFromUpdate,
  selectNewestCertificationProgress,
  toCertificationRunLiveProgress,
} from '../domain/certificationExecutionProgress';
import type {
  CertificationCampaignExecutionPageDto,
  CertificationCampaignRunLiveProgressDto,
  CertificationCampaignRunProgressDto,
  CertificationCampaignRunResultDto,
  CertificationCampaignRunSummaryDto,
  CertificationRunStatus,
} from '../domain/certificationExecution.types';

const ACTIVE_RUN_STATUSES = new Set<CertificationRunStatus>(['Queued', 'Running']);

function sameProgress(
  left: CertificationCampaignRunLiveProgressDto | null | undefined,
  right: CertificationCampaignRunLiveProgressDto | null | undefined,
): boolean {
  if (!left || !right) return left === right;
  return String(left.queueItemId) === String(right.queueItemId)
    && left.status === right.status
    && left.isTerminal === right.isTerminal
    && left.progressPercent === right.progressPercent
    && left.progressCurrent === right.progressCurrent
    && left.progressTotal === right.progressTotal
    && left.progressMessage === right.progressMessage
    && left.errorMessage === right.errorMessage
    && left.lastProgressAt === right.lastProgressAt;
}

export function isActiveCertificationRun(status: CertificationRunStatus | string | null | undefined): boolean {
  return Boolean(status) && ACTIVE_RUN_STATUSES.has(status as CertificationRunStatus);
}

export function isTerminalCertificationRun(status: CertificationRunStatus | string | null | undefined): boolean {
  return Boolean(status) && !isActiveCertificationRun(status);
}

export function useCertificationRunQuery(runId: EntityId | null | undefined,
  { includeDetail = true }: { includeDetail?: boolean } = {}) {
  const queryClient = useQueryClient();
  const subscribeRealtime = useExecutionQueueRealtime();
  const effectiveRunId = runId || ('none' as EntityId);
  const liveQueryKey = useMemo(
    () => DOMAIN_QUERIES.certificationCampaignRuns.keys.progress(effectiveRunId),
    [effectiveRunId],
  );
  const [latestProgress, setLatestProgress] = useState<CertificationCampaignRunLiveProgressDto | null>(null);
  const liveQuery = useQuery<CertificationCampaignRunProgressDto, Error>({
    queryKey: liveQueryKey,
    queryFn: ({ signal }) => {
      if (!runId) throw new Error('ID de ejecución no provisto.');
      return certificationExecutionsApi.fetchRunProgress(runId, signal);
    },
    enabled: Boolean(runId),
    ...DOMAIN_QUERIES.certificationCampaignRuns.item,
    staleTime: 0,
    gcTime: 0,
    refetchOnMount: 'always',
    meta: governedOperationCollectionQueryMeta<
      CertificationCampaignRunProgressDto,
      CertificationCampaignRunSummaryDto
    >(
      'CertificationCampaignRun',
      data => [data.run],
      (data, runs) => ({ ...data, run: runs[0] ?? data.run }),
      'item',
    ),
    refetchInterval: query => governedOperationFallbackInterval(visibleEntityOperations(query.state.data?.run)),
    refetchIntervalInBackground: false,
  });
  const liveRead = useRef({ id: effectiveRunId, ready: false });
  if (liveRead.current.id !== effectiveRunId) liveRead.current = { id: effectiveRunId, ready: false };
  if (liveQuery.isFetchedAfterMount && liveQuery.isSuccess && !liveQuery.isRefetchError && !liveQuery.isFetching) liveRead.current.ready = true;
  const liveData = liveRead.current.ready ? liveQuery.data : undefined;
  const progress = selectNewestCertificationProgress(latestProgress, liveData?.progress);
  const active = isActiveCertificationRun(liveData?.run.status) || progress?.isTerminal === false;
  const terminal = isTerminalCertificationRun(liveData?.run.status) && !active;
  const fullQuery = useQuery<CertificationCampaignRunResultDto, Error>({
    queryKey: DOMAIN_QUERIES.certificationCampaignRuns.keys.item(includeDetail ? effectiveRunId : ('none' as EntityId)),
    queryFn: ({ signal }) => {
      if (!runId) throw new Error('ID de ejecución no provisto.');
      return certificationExecutionsApi.fetchRunDetail(runId, signal);
    },
    enabled: Boolean(runId) && terminal && includeDetail,
    ...DOMAIN_QUERIES.certificationCampaignRuns.item,
    staleTime: 0,
    refetchOnMount: 'always',
    meta: governedOperationCollectionQueryMeta<
      CertificationCampaignRunResultDto,
      CertificationCampaignRunSummaryDto
    >(
      'CertificationCampaignRun',
      data => [data.run],
      (data, runs) => ({ ...data, run: runs[0] ?? data.run }),
      'item',
    ),
    refetchInterval: query => governedOperationFallbackInterval(visibleEntityOperations(query.state.data?.run)),
    refetchIntervalInBackground: false,
  });
  const fullRead = useRef({ id: effectiveRunId, includeDetail, ready: false });
  if (fullRead.current.id !== effectiveRunId || fullRead.current.includeDetail !== includeDetail)
    fullRead.current = { id: effectiveRunId, includeDetail, ready: false };
  if (fullQuery.isFetchedAfterMount && fullQuery.isSuccess && !fullQuery.isRefetchError && !fullQuery.isFetching) fullRead.current.ready = true;
  const fullData = includeDetail && fullRead.current.ready ? fullQuery.data : undefined;
  const queueItemId = liveData?.run.executionQueueItemId ?? liveData?.progress?.queueItemId ?? null;

  useEffect(() => {
    setLatestProgress(null);
  }, [runId]);

  useEffect(() => {
    if (!runId || !queueItemId || terminal) return undefined;

    return subscribeRealtime({
      executionQueueProgressChanged: progress => {
        if (String(progress.queueItemId) !== String(queueItemId)) return;
        setLatestProgress(previous => selectNewestCertificationProgress(certificationProgressFromUpdate(progress), previous));
      },
      executionQueueJobsChanged: items => {
        const item = items.find(candidate => String(candidate.id) === String(queueItemId));
        if (!item) return;
        setLatestProgress(previous => selectNewestCertificationProgress(toCertificationRunLiveProgress(item), previous));
        void queryClient.invalidateQueries({ queryKey: liveQueryKey, exact: true });
      },
      reconnected: () => {
        void queryClient.invalidateQueries({ queryKey: liveQueryKey, exact: true });
      },
    });
  }, [liveQueryKey, queryClient, queueItemId, runId, subscribeRealtime, terminal]);

  const fullySynchronized = terminal && Boolean(includeDetail ? fullData : liveData);
  const waitingForCompleteDetail = active || (includeDetail && terminal && !fullData && !fullQuery.error);

  useEffect(() => {
    if (!runId || !progress) return;

    queryClient.setQueriesData<CertificationCampaignExecutionPageDto>(
      { queryKey: DOMAIN_QUERIES.certificationCampaignRuns.keys.table },
      current => {
        if (!current) return current;
        let changed = false;
        const items = current.items.map(run => {
          if (String(run.id) !== String(runId)) return run;
          const synchronizedProgress = selectNewestCertificationProgress(progress, run.progress);
          if (sameProgress(run.progress, synchronizedProgress)) return run;
          changed = true;
          return { ...run, progress: synchronizedProgress };
        });
        return changed ? { ...current, items } : current;
      },
    );
  }, [progress, queryClient, runId]);

  return {
    // La respuesta live sirve exclusivamente para seguir estado y progreso. No
    // es un segundo modelo de pantalla ni debe convertirse en contenido parcial.
    detail: fullData ?? null,
    run: fullData?.run ?? liveData?.run ?? null,
    progress,
    isActive: active,
    isTerminal: terminal,
    fullySynchronized,
    finalizing: includeDetail && terminal && fullQuery.isFetching && !fullData,
    fullError: includeDetail ? fullQuery.error : null,
    loading: !liveRead.current.ready || waitingForCompleteDetail,
    isFetching: liveQuery.isFetching || (includeDetail && fullQuery.isFetching),
    isError: liveQuery.isError || (includeDetail && terminal && fullQuery.isError),
    error: liveQuery.error ?? (includeDetail && terminal ? fullQuery.error : null),
    refetch: async () => {
      const live = await liveQuery.refetch();
      if (includeDetail && isTerminalCertificationRun(live.data?.run.status) && live.data?.progress?.isTerminal !== false) {
        await fullQuery.refetch();
      }
      return live;
    },
  };
}
