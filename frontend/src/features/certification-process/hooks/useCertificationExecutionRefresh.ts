import { useEffect } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useExecutionQueueRealtime } from '@/shared/governed-operations/ExecutionQueueRealtimeProvider';
import type { ExecutionQueueItem } from '@/features/worker-operations/workerOperationsTypes';
import type {
  CertificationCampaignExecutionPageDto,
  CertificationCampaignRunSummaryDto,
} from '../domain/certificationExecution.types';
import { CERTIFICATION_PROGRESS_FALLBACK_INTERVAL_MS, certificationProgressFromUpdate, certificationRunHasActiveJob, selectNewestCertificationProgress, toCertificationRunLiveProgress } from '../domain/certificationExecutionProgress';
import type { CampaignRow } from '../certificationProcessModel';

/** Refresca sólo las consultas de certificación mientras su pantalla está abierta. */
export function useCertificationExecutionRefresh() {
  const queryClient = useQueryClient();
  const subscribe = useExecutionQueueRealtime();
  useEffect(() => {
    let timer: ReturnType<typeof setTimeout> | undefined;
    const requestedDiscoveryQueueIds = new Map<string, number>();
    const refreshedTerminalQueueIds = new Set<string>();
    const refresh = () => {
      if (timer) return;
      timer = setTimeout(() => {
        timer = undefined;
        void Promise.all([
          queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.certificationCampaignRuns.keys.domain, refetchType: 'active' }),
          queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.certificationCampaigns.keys.table, refetchType: 'active' }),
          queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.certificationCampaigns.keys.operational, refetchType: 'active' }),
          queryClient.invalidateQueries({ queryKey: [...DOMAIN_QUERIES.dashboard.keys.domain, 'workbench'], refetchType: 'active' }),
        ]);
      }, 500);
    };
    const patchProgress = (queueItemId: string, progress: CertificationCampaignRunSummaryDto['progress']) => {
      let matched = false;
      queryClient.setQueriesData<CertificationCampaignExecutionPageDto>(
        { queryKey: DOMAIN_QUERIES.certificationCampaignRuns.keys.table },
        current => {
          if (!current) return current;
          let changed = false;
          const items = current.items.map(run => {
            if (!certificationRunHasActiveJob(run)
                || String(run.executionQueueItemId) !== queueItemId) return run;
            refreshedTerminalQueueIds.delete(queueItemId);
            matched = true;
            const selected = selectNewestCertificationProgress(progress ?? null, run.progress);
            if (selected === run.progress) return run;
            changed = true;
            return { ...run, progress: selected };
          });
          return changed ? { ...current, items } : current;
        },
      );
      queryClient.setQueryData<CampaignRow[]>(
        DOMAIN_QUERIES.certificationCampaigns.keys.table,
        current => {
          if (!current) return current;
          let changed = false;
          const campaigns = current.map(campaign => {
            if (!campaign.activeRunProgress || campaign.activeRunProgress.isTerminal
              || String(campaign.activeRunProgress.queueItemId) !== queueItemId) return campaign;
            refreshedTerminalQueueIds.delete(queueItemId);
            matched = true;
            const selected = selectNewestCertificationProgress(progress ?? null, campaign.activeRunProgress);
            if (selected === campaign.activeRunProgress) return campaign;
            changed = true;
            return { ...campaign, activeRunProgress: selected };
          });
          return changed ? campaigns : current;
        },
      );
      if (matched && progress?.isTerminal && !refreshedTerminalQueueIds.has(queueItemId)) {
        refreshedTerminalQueueIds.add(queueItemId);
        refresh();
      }
    };
    const patchActiveRuns = (jobs: ExecutionQueueItem[]) => {
      const certificationJobs = jobs.filter(job =>
        job.jobType.startsWith('CertificationCampaign') || job.entityType === 'CertificationCampaign');
      if (certificationJobs.length === 0) return;

      const jobsById = new Map(certificationJobs.map(job => [String(job.id), job]));
      const matchedQueueIds = new Set<string>();
      queryClient.setQueriesData<CertificationCampaignExecutionPageDto>(
        { queryKey: DOMAIN_QUERIES.certificationCampaignRuns.keys.table },
        current => {
          if (!current) return current;
          let changed = false;
          const items = current.items.map((run): CertificationCampaignRunSummaryDto => {
            if (!certificationRunHasActiveJob(run) || !run.executionQueueItemId) return run;
            const job = jobsById.get(String(run.executionQueueItemId));
            if (!job) return run;

            matchedQueueIds.add(String(job.id));
            requestedDiscoveryQueueIds.delete(String(job.id));
            refreshedTerminalQueueIds.delete(String(job.id));
            const progress = selectNewestCertificationProgress(toCertificationRunLiveProgress(job), run.progress)!;
            if (
              run.progress?.progressPercent === progress.progressPercent
              && run.progress?.status === progress.status
              && run.progress?.progressMessage === progress.progressMessage
              && run.progress?.progressCurrent === progress.progressCurrent
              && run.progress?.progressTotal === progress.progressTotal
              && run.progress?.isTerminal === progress.isTerminal
              && run.progress?.errorMessage === progress.errorMessage
              && run.progress?.lastProgressAt === progress.lastProgressAt
            ) {
              return run;
            }
            changed = true;
            return { ...run, progress };
          });
          return changed ? { ...current, items } : current;
        },
      );

      queryClient.setQueryData<CampaignRow[]>(
        DOMAIN_QUERIES.certificationCampaigns.keys.table,
        current => {
          if (!current) return current;
          let changed = false;
          const campaigns = current.map(campaign => {
            const queueItemId = campaign.activeRunProgress?.queueItemId;
            if (!queueItemId || campaign.activeRunProgress?.isTerminal) return campaign;
            const job = jobsById.get(String(queueItemId));
            if (!job) return campaign;

            matchedQueueIds.add(String(job.id));
            requestedDiscoveryQueueIds.delete(String(job.id));
            refreshedTerminalQueueIds.delete(String(job.id));
            const progress = selectNewestCertificationProgress(toCertificationRunLiveProgress(job), campaign.activeRunProgress)!;
            if (
              campaign.activeRunProgress?.progressPercent === progress.progressPercent
              && campaign.activeRunProgress?.status === progress.status
              && campaign.activeRunProgress?.progressMessage === progress.progressMessage
              && campaign.activeRunProgress?.progressCurrent === progress.progressCurrent
              && campaign.activeRunProgress?.progressTotal === progress.progressTotal
              && campaign.activeRunProgress?.isTerminal === progress.isTerminal
              && campaign.activeRunProgress?.errorMessage === progress.errorMessage
              && campaign.activeRunProgress?.lastProgressAt === progress.lastProgressAt
            ) return campaign;

            changed = true;
            return { ...campaign, activeRunProgress: progress };
          });
          return changed ? campaigns : current;
        },
      );

      // Sin una fila vinculada puede tratarse de una ejecución recién creada.
      // Al llegar a terminal se trae el estado canónico y el resto de resultados.
      const unmatchedQueueIds = certificationJobs
        .filter(job => !toCertificationRunLiveProgress(job).isTerminal)
        .map(job => String(job.id))
        .filter(queueItemId => !matchedQueueIds.has(queueItemId))
        .filter(queueItemId => {
          const requestedAt = requestedDiscoveryQueueIds.get(queueItemId);
          return requestedAt === undefined || Date.now() - requestedAt >= CERTIFICATION_PROGRESS_FALLBACK_INTERVAL_MS;
        });
      if (unmatchedQueueIds.length > 0) {
        unmatchedQueueIds.forEach(queueItemId => requestedDiscoveryQueueIds.set(queueItemId, Date.now()));
        refresh();
      }
      const terminalQueueIds = certificationJobs
        .filter(job => toCertificationRunLiveProgress(job).isTerminal)
        .map(job => String(job.id))
        .filter(queueItemId => !refreshedTerminalQueueIds.has(queueItemId));
      if (terminalQueueIds.length > 0) {
        terminalQueueIds.forEach(queueItemId => {
          refreshedTerminalQueueIds.add(queueItemId);
          requestedDiscoveryQueueIds.delete(queueItemId);
        });
        refresh();
      }
    };
    const unsubscribe = subscribe({
      executionQueueProgressChanged: update => {
        patchProgress(String(update.queueItemId), certificationProgressFromUpdate(update));
      },
      executionQueueJobsChanged: patchActiveRuns,
      reconnected: refresh,
    });
    return () => { unsubscribe(); clearTimeout(timer); };
  }, [queryClient, subscribe]);
}
