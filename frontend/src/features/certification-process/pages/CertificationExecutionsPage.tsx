import { useResourcePermission } from '@/features/auth/AuthContext';
import { UserCardIconBadge } from '@/components/svgIcon/svgIcon';
import { accessDeviationsForRunNavigation } from '@/features/access-deviations/domain/accessDeviationsNavigation';
import type { EntityId } from '@/shared/entityId';
import {
  useExecutionQueueRealtime,
  useExecutionQueueRealtimeConnected,
} from '@/shared/governed-operations/ExecutionQueueRealtimeProvider';
import { useToastNotification } from '@/shared/hooks/useToastNotification';
import { useEntityNavigation } from '@/shared/hooks/useEntityNavigation';
import { useModalSelection } from '@/shared/hooks/useModalSelection';
import { RefreshButton } from '@/shared/ui/Buttons/RefreshButton';
import {
  DataTableGroupingControl,
  type DataTableRowGrouping,
} from '@/shared/ui/DataTable';
import { DateRangePillFilter } from '@/shared/ui/FilterBar/DateRangePillFilter';
import { PillGroup } from '@/shared/ui/FilterBar/PillGroup';
import { RemovableFilterPill } from '@/shared/ui/FilterBar/RemovableFilterPill';
import { SearchInput } from '@/shared/ui/Inputs/ExpandableSearchInput';
import { PageContainer } from '@/shared/ui/PageContainer/PageContainer';
import { PageHeader } from '@/shared/ui/PageHeader/PageHeader';
import { WORKER_OPERATIONS_LABEL } from '@/shared/constants/workerNavigationLabels';
import { SplitLayout } from '@/shared/ui/SplitLayout/SplitLayout';
import { useModalManager } from '@/shared/ui/SplitLayout/useModalManager';
import { TableFilters, type TableFilterDefinition } from '@/shared/ui/TableFilters';
import { PlayCircle } from 'lucide-react';
import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { useLocation } from 'react-router-dom';
import {
  getCertificationExecutionColumns,
  type CertificationExecutionLaunchPresentation,
} from '../components/executions/certificationExecutionColumns';
import { CertificationExecutionsKPIs } from '../components/executions/CertificationExecutionsKPIs';
import {
  CERTIFICATION_EXECUTION_STATUS_GROUPS,
  resolveCertificationExecutionStatus,
} from '../components/executions/certificationExecutionStatusGroups';
import { CertificationRunDetailView } from '../components/executions/CertificationRunDetailView';
import { CAMPAIGN_EXECUTION_MODE_GROUPS } from '../components/table/campaignExecutionModeGroups';
import {
  CAMPAIGN_GROUPING_OPTIONS,
  type CampaignGroupingMode,
} from '../components/table/campaignGroupingOptions';
import { useCertificationExecutionRefresh } from '../hooks/useCertificationExecutionRefresh';
import { useCertificationManualExecutionReason } from '../hooks/useCertificationManualExecutionReason';
import { useCertificationRunsQuery } from '../hooks/useCertificationRunsQuery';
import { selectNewestCertificationProgress } from '../domain/certificationExecutionProgress';
import { CERTIFICATION_EXECUTION_STATUS_FILTER_OPTIONS } from '../domain/certificationExecutionStatusFilters';
import { certificationExecutionsApi } from '../services/certificationExecutionsApi';
import { waitForCertificationRun } from '../services/certificationExecutionStartTracker';

import {
  readCertificationCampaignsRouteState,
} from '../domain/certificationCampaignsNavigation';
import {
  resolveCertificationExecutionMode,
  type CampaignRunRow,
  type ExecutionQueueItemReferenceDto,
} from '../domain/certificationExecution.types';
import { CatalogReportExportAction } from '@/features/reports-catalog/components/CatalogReportExportAction';
import { certificationRunListColumns } from '@/features/reports-catalog/report-columns/governanceAndCertificationListColumns';

export interface CertificationExecutionsPageProps {
  pageSize?: number;
  initialRunId?: string | null;
  configuredCampaignsCount?: number;
}

const RUN_DETAIL_HISTORY_SCOPE = 'certification-executions:run';

interface ExecutionLaunchFeedback extends CertificationExecutionLaunchPresentation {
  toastMessage: string;
  failed: boolean;
}

interface ActiveExecutionLaunch extends CertificationExecutionLaunchPresentation {
  campaignName: string;
}

interface OptimisticCampaignRun extends CampaignRunRow {
  optimisticTargetRunId?: EntityId;
  optimisticQueueItemId?: EntityId;
  optimisticSourceRunId: EntityId;
  optimisticStartedAfter: string;
  resolvedRun?: CampaignRunRow;
}

interface AnchoredCampaignRun extends CampaignRunRow {
  optimisticRowKey?: EntityId;
}

function certificationRunTableRowId(run: CampaignRunRow): EntityId {
  if ('optimisticRowKey' in run && typeof run.optimisticRowKey === 'string') {
    return run.optimisticRowKey;
  }
  return run.id;
}

function findRealRunReplacement(
  optimisticRun: OptimisticCampaignRun,
  realRuns: readonly CampaignRunRow[],
): CampaignRunRow | undefined {
  return realRuns.find((realRun) => {
    if (realRun.isOptimistic) return false;
    if (optimisticRun.optimisticTargetRunId) {
      return String(realRun.id) === String(optimisticRun.optimisticTargetRunId);
    }
    return Boolean(optimisticRun.optimisticQueueItemId)
      && (String(realRun.executionQueueItemId) === String(optimisticRun.optimisticQueueItemId)
        || String(realRun.progress?.queueItemId) === String(optimisticRun.optimisticQueueItemId))
      || (String(realRun.campaignId) === String(optimisticRun.campaignId)
        && String(realRun.id) !== String(optimisticRun.optimisticSourceRunId)
        && new Date(realRun.startedAt).getTime() >= new Date(optimisticRun.optimisticStartedAfter).getTime());
  });
}

function normalizeQueueStatus(status: string): string {
  return status.trim().replace(/[\s_-]/g, '').toLowerCase();
}

function executionLaunchFeedback(
  run: CampaignRunRow,
  optimisticRunId: EntityId,
  queueItem: ExecutionQueueItemReferenceDto
): ExecutionLaunchFeedback {
  const status = normalizeQueueStatus(queueItem.status);
  const percentage = Number.isFinite(queueItem.progressPercent)
    ? ` · ${Math.max(0, Math.min(100, Math.round(queueItem.progressPercent ?? 0)))}%`
    : '';
  const detail = queueItem.progressMessage?.trim();
  const launch = {
    runId: optimisticRunId,
    campaignId: run.campaignId,
    progressPercent: Math.max(0, Math.min(100, Math.round(queueItem.progressPercent ?? 0))),
    progressMessage: detail || undefined,
    progressStatus: queueItem.status,
  };

  if (status === 'running' || status === 'processing') {
    return {
      ...launch,
      label: `Procesando${percentage}`,
      toastMessage: detail || `El worker está procesando la ejecución${percentage}.`,
      failed: false,
    };
  }
  if (status.startsWith('completed') || status === 'succeeded') {
    return {
      ...launch,
      label: 'Preparando resultado',
      toastMessage: 'El worker finalizó. Estamos preparando la ejecución para que esté disponible.',
      failed: false,
    };
  }
  if (status === 'retry') {
    const attempt = queueItem.attempts
      ? ` · intento ${queueItem.attempts}${queueItem.maxAttempts ? `/${queueItem.maxAttempts}` : ''}`
      : '';
    return {
      ...launch,
      label: `Reintentando${attempt}`,
      toastMessage: detail || 'El worker reintentará la ejecución. Seguimos esperando una actualización.',
      failed: false,
    };
  }
  if (status === 'paused') {
    return {
      ...launch,
      label: 'Pausada en el worker',
      toastMessage: detail || 'La ejecución está pausada en el worker. Seguimos esperando una actualización.',
      failed: false,
    };
  }
  if (status === 'failed' || status === 'cancelled' || status === 'canceled' || status === 'rejected') {
    return {
      ...launch,
      label: status === 'failed' ? 'Falló en el worker' : 'Cancelada',
      toastMessage: queueItem.errorMessage || detail || 'La ejecución no pudo iniciarse.',
      failed: true,
    };
  }

  const waitingForResource = Boolean(queueItem.waitingForResource || queueItem.waitingReasonCode);
  return {
    ...launch,
    label: waitingForResource ? 'Esperando recurso' : 'En cola',
    toastMessage: detail || (waitingForResource
      ? 'El worker está esperando un recurso. Te avisaremos cuando la ejecución esté disponible.'
      : 'La ejecución está en cola. Te avisaremos cuando el worker la publique.'),
    failed: false,
  };
}

/**
 * Pantalla de Campañas ejecutadas (/certification-campaigns).
 * Visualización, filtros, auditoría y trazabilidad de ejecuciones con KPIs y SplitLayout fullscreen.
 */
export function CertificationExecutionsPage(props: CertificationExecutionsPageProps) {
  const canRead = useResourcePermission('CertificationCampaignRun.Read');
  if (!canRead) return <PageContainer><p role="status">No tenés permiso para consultar Campañas ejecutadas.</p></PageContainer>;
  return <CertificationExecutionsContent {...props} />;
}

function CertificationExecutionsContent({
  pageSize = 10,
  initialRunId = null,
  configuredCampaignsCount = 0,
}: CertificationExecutionsPageProps) {
  const canRunAgain = useResourcePermission('CertificationCampaignRun.ExecuteAgain');
  const canReadDeviations = useResourcePermission('AccessDeviation.Read');
  const location = useLocation();
  const navigateEntity = useEntityNavigation();
  const {
    notifyLoading,
    notifySuccess,
    notifyError,
    notifyWarning,
    dismissNotification,
  } = useToastNotification();
  const wasDetailOpenRef = useRef(false);
  const isMountedRef = useRef(false);
  const runStartTrackingRef = useRef<Map<string, AbortController>>(new Map());
  const activeExecutionLaunchKeysRef = useRef<Set<string>>(new Set());
  const executionLaunchToastIdsRef = useRef<Set<string>>(new Set());
  const executionLaunchesRef = useRef<Record<string, ActiveExecutionLaunch>>({});
  const [executionLaunches, setExecutionLaunches] = useState<Record<string, ActiveExecutionLaunch>>({});
  const [optimisticRuns, setOptimisticRuns] = useState<OptimisticCampaignRun[]>([]);

  const navigationState = useMemo(
    () => readCertificationCampaignsRouteState(location.state),
    [location.state],
  );
  const campaignFilterId = navigationState?.filterCampaignId ?? null;
  const runFilterId = navigationState?.filterRunId ?? null;
  const modalManager = useModalManager<CampaignRunRow>();
  const runsQuery = useCertificationRunsQuery(configuredCampaignsCount, runFilterId, pageSize);
  const { revalidate: revalidateRuns } = runsQuery;
  const { requestManualReason, runReasonPolicy } = useCertificationManualExecutionReason();
  const executePolicyUnavailableReason = runReasonPolicy.isReady && runReasonPolicy.operationReasonMode
    ? undefined
    : runReasonPolicy.isLoading
      ? 'Consultando la política de ejecución.'
      : 'No se pudo consultar la política de ejecución.';
  useCertificationExecutionRefresh();
  const subscribeToExecutionQueue = useExecutionQueueRealtime();
  const executionQueueConnected = useExecutionQueueRealtimeConnected();
  const [groupingMode, setGroupingMode] = useState<CampaignGroupingMode>('status');
  const selectedRunId = navigationState?.runId ?? initialRunId;
  const runNavigation = {
    id: selectedRunId,
    mode: selectedRunId ? 'view' as const : null,
  };

  useEffect(() => {
    isMountedRef.current = true;
    return () => {
      isMountedRef.current = false;
      for (const controller of runStartTrackingRef.current.values()) controller.abort();
      for (const toastId of executionLaunchToastIdsRef.current) dismissNotification(toastId);
      runStartTrackingRef.current.clear();
      activeExecutionLaunchKeysRef.current.clear();
      executionLaunchToastIdsRef.current.clear();
    };
  }, [dismissNotification]);

  const clearCampaignFilter = () => {
    navigateEntity({
      strategy: 'state',
      selection: [
        ['filterCampaignId', null],
        ['filterRunId', null],
        ['campaignName', null],
        ['runId', null],
        ['runTab', null], ['certificationItemId', null],
        ['campaignId', null],
        ['viewId', null],
        ['id', null],
        ['mode', null],
      ],
      detailHistory: {
        scope: RUN_DETAIL_HISTORY_SCOPE,
        open: false,
        currentOpen: Boolean(runNavigation.id),
        closeBehavior: 'replace',
      },
    });
  };

  const selectionManager = useMemo(() => ({
    openViewById: (id: EntityId) => (
      modalManager.isViewing && String(modalManager.selectedId) === String(id)
        ? Promise.resolve(true)
        : modalManager.openViewById(id)
    ),
    openEditById: modalManager.openEditById,
    closeModal: modalManager.closeModal,
  }), [modalManager]);

  useModalSelection({
    manager: selectionManager,
    id: runNavigation.id,
    mode: runNavigation.mode,
    closeWhenUnselected: true,
  });

  // Si SplitLayout cierra el detalle, sincroniza una sola vez la selección de history.state.
  useEffect(() => {
    if (modalManager.activeContent !== 'none') {
      wasDetailOpenRef.current = true;
      return;
    }
    if (!wasDetailOpenRef.current) return;

    wasDetailOpenRef.current = false;
    if (runNavigation.id) {
      navigateEntity({
        strategy: 'state',
        selection: [['runId', null], ['runTab', null], ['certificationItemId', null], ['viewId', null], ['id', null]],
        detailHistory: {
          scope: RUN_DETAIL_HISTORY_SCOPE,
          open: false,
          currentOpen: true,
        },
      });
    }
  }, [modalManager.activeContent, navigateEntity, runNavigation.id]);

  // Notificación toast ante errores de red o servidor
  useEffect(() => {
    if (runsQuery.isError && runsQuery.error) {
      notifyError(runsQuery.error.message || 'Error al cargar las ejecuciones de certificación.');
    }
  }, [runsQuery.isError, runsQuery.error, notifyError]);

  const handleOpenRun = useCallback((run: CampaignRunRow, tab: 'summary' | 'findings' | 'incidents' = 'summary') => {
    navigateEntity({
      strategy: 'state',
      selection: [
        ['runId', run.id],
        ['runTab', tab], ['certificationItemId', null],
        ['campaignId', null],
        ['viewId', null],
        ['id', null],
        ['mode', null],
      ],
      detailHistory: {
        scope: RUN_DETAIL_HISTORY_SCOPE,
        open: true,
        currentOpen: Boolean(runNavigation.id),
      },
    });
  }, [navigateEntity, runNavigation.id]);

  const handleOpenDeviations = useCallback((run: CampaignRunRow) => {
    const target = accessDeviationsForRunNavigation(run.id);
    navigateEntity({
      strategy: 'state',
      pathname: target.to,
      preserveCurrentSearch: false,
      selection: [
        ['tab', target.state.tab],
        ['runId', target.state.runId],
      ],
    });
  }, [navigateEntity]);

  const setActiveExecutionLaunch = useCallback((
    campaignName: string,
    presentation: CertificationExecutionLaunchPresentation
  ) => {
    if (!isMountedRef.current) return;
    const runKey = String(presentation.runId);
    const launch: ActiveExecutionLaunch = {
      ...presentation,
      campaignName,
    };
    executionLaunchesRef.current = {
      ...executionLaunchesRef.current,
      [runKey]: launch,
    };
    setExecutionLaunches(executionLaunchesRef.current);
  }, []);

  const clearActiveExecutionLaunch = useCallback((runId: EntityId, campaignId: EntityId) => {
    const runKey = String(runId);
    const campaignKey = String(campaignId);
    const remaining = { ...executionLaunchesRef.current };
    delete remaining[runKey];
    executionLaunchesRef.current = remaining;
    if (isMountedRef.current) setExecutionLaunches(remaining);
    activeExecutionLaunchKeysRef.current.delete(campaignKey);
  }, []);

  const handleExecuteCampaign = useCallback(async (run: CampaignRunRow) => {
    const campaignKey = String(run.campaignId);
    if (
      activeExecutionLaunchKeysRef.current.has(campaignKey)
      || run.status === 'Queued'
      || run.status === 'Running'
    ) return;

    const reason = await requestManualReason(run.campaignName, false);
    if (reason === null) return;

    activeExecutionLaunchKeysRef.current.add(campaignKey);
    const startedAfter = new Date(Date.now() - 5_000);
    const toastId = `certification-execution-launch-${run.campaignId}`;
    executionLaunchToastIdsRef.current.add(toastId);
    let acceptedByWorker = false;
    let retainOptimisticRun = false;
    let controller: AbortController | null = null;
    const optimisticRun: OptimisticCampaignRun = {
      id: `optimistic-${run.campaignId}-${Date.now()}`,
      campaignId: run.campaignId,
      campaignName: run.campaignName,
      code: run.code,
      runNumber: '—',
      executionMode: run.executionMode,
      executionQueueItemId: null,
      status: 'Running',
      startedAt: new Date().toISOString(),
      finishedAt: null,
      totalItems: 0,
      accessCount: 0,
      incidentCount: 0,
      compliantAccessCount: 0,
      compliantCount: 0,
      missingCount: 0,
      excessCount: 0,
      orphanCount: 0,
      forbiddenCount: 0,
      remediationCount: 0,
      evaluationVersion: '',
      message: 'Iniciando ejecución...',
      evaluatedCount: 0,
      notEvaluableCount: 0,
      evidenceStatus: '',
      availableEvidenceSourceCount: 0,
      unavailableEvidenceSourceCount: 0,
      retryOfRunId: null,
      deviationCount: 0,
      systemTimeZoneId: run.systemTimeZoneId || '',
      verifiedAt: null,
      verificationComment: '',
      canVerify: false,
      rowVersion: '',
      isOptimistic: true,
      optimisticSourceRunId: run.id,
      optimisticStartedAfter: startedAfter.toISOString(),
    };

    setActiveExecutionLaunch(run.campaignName, {
      runId: optimisticRun.id,
      campaignId: run.campaignId,
      label: 'En cola',
      showTransientStatus: true,
      progressPercent: 0,
      progressMessage: 'La ejecución está en cola.',
      progressStatus: 'Queued',
    });

    setOptimisticRuns((prev) => [
      optimisticRun,
      ...prev.filter((r) => String(r.campaignId) !== campaignKey),
    ]);

    notifyLoading(
      `En cola. Seguiremos el estado hasta que la ejecución esté disponible. — “${run.campaignName}”`,
      190_000,
      toastId
    );

    try {
      const response = await certificationExecutionsApi.executeCampaign(run.campaignId, reason);
      if (!isMountedRef.current) return;

      const queueItem = response.queueItem;
      const governedTask = response.governedTask;
      if (!queueItem && !governedTask) {
        throw new Error('El backend aceptó la solicitud, pero no devolvió el identificador del trabajo en cola.');
      }
      acceptedByWorker = true;
      retainOptimisticRun = true;
      if (queueItem) {
        setOptimisticRuns((current) => current.map((optimistic) =>
          optimistic.id === optimisticRun.id
            ? { ...optimistic, optimisticQueueItemId: queueItem.id }
            : optimistic
        ));
      }
      void revalidateRuns();

      if (queueItem) {
        const initialFeedback = executionLaunchFeedback(run, optimisticRun.id, queueItem);
        setActiveExecutionLaunch(run.campaignName, {
          ...initialFeedback,
          showTransientStatus: true,
        });
        if (!initialFeedback.failed) {
          notifyLoading(
            `${initialFeedback.toastMessage} — “${run.campaignName}”`,
            190_000,
            toastId
          );
        }
      } else {
        setActiveExecutionLaunch(run.campaignName, {
          runId: optimisticRun.id,
          campaignId: run.campaignId,
          label: 'Pendiente de ejecución',
          showTransientStatus: true,
          progressPercent: 0,
          progressMessage: response.message,
          progressStatus: 'PendingExecution',
        });
        notifyLoading(
          `${response.message} — “${run.campaignName}”`,
          190_000,
          toastId
        );
      }

      controller = new AbortController();
      runStartTrackingRef.current.set(campaignKey, controller);
      const trackingResult = await waitForCertificationRun(run.campaignId, startedAfter, {
        queueItemId: queueItem?.id,
        initialQueueItem: queueItem ?? undefined,
        subscribe: subscribeToExecutionQueue,
        realtimeConnected: executionQueueConnected,
        signal: controller.signal,
        onQueueItem: queueItem ? (currentQueueItem) => {
          if (!isMountedRef.current) return;
          const feedback = executionLaunchFeedback(run, optimisticRun.id, currentQueueItem);
          setActiveExecutionLaunch(run.campaignName, {
            ...feedback,
            showTransientStatus: true,
          });
          if (!feedback.failed) {
            notifyLoading(
              `${feedback.toastMessage} — “${run.campaignName}”`,
              190_000,
              toastId
            );
          }
        } : undefined,
      });
      if (!isMountedRef.current) return;
      if (runStartTrackingRef.current.get(campaignKey) === controller) {
        runStartTrackingRef.current.delete(campaignKey);
      }

      if (trackingResult.status === 'failed') {
        retainOptimisticRun = false;
        await revalidateRuns();
        if (!isMountedRef.current) return;
        notifyError(
          trackingResult.message,
          `No se pudo iniciar — “${run.campaignName}”`,
          8_000,
          toastId,
          { presentation: 'toast' }
        );
        return;
      }

      if (trackingResult.status === 'timeout') {
        await revalidateRuns();
        if (!isMountedRef.current) return;
        notifyWarning(
          `La ejecución continúa en el worker — “${run.campaignName}”`,
          `El trabajo puede continuar en el Worker. Revisalo en ${WORKER_OPERATIONS_LABEL} o Campañas ejecutadas.`,
          10_000,
          toastId
        );
        return;
      }

      const runId = String(trackingResult.runId);
      let resolvedRun = trackingResult.run;
      if (!resolvedRun) {
        try {
          resolvedRun = (await certificationExecutionsApi.fetchRunProgress(trackingResult.runId)).run;
        } catch {
          // La fila optimista permanece visible hasta que la consulta tabular
          // publique exactamente este runId.
        }
      }
      setOptimisticRuns((current) => current.map((optimistic) =>
        optimistic.id === optimisticRun.id
          ? {
            ...optimistic,
            optimisticTargetRunId: trackingResult.runId,
            resolvedRun: resolvedRun ?? optimistic.resolvedRun,
          }
          : optimistic
      ));
      const openExecution = () => {
        navigateEntity({
          strategy: 'state',
          selection: [
            ['filterCampaignId', null],
            ['campaignName', null],
            ['campaignId', null],
            ['runId', runId],
            ['runTab', 'summary'], ['certificationItemId', null],
            ['viewId', null],
            ['id', null],
          ],
          detailHistory: {
            scope: RUN_DETAIL_HISTORY_SCOPE,
            open: true,
            currentOpen: Boolean(runNavigation.id),
          },
        });
      };

      await revalidateRuns();
      if (!isMountedRef.current) return;
      notifySuccess(
        `Disponible — “${run.campaignName}”`,
        10_000,
        toastId,
        { label: 'Abrir ejecución', onClick: openExecution }
      );
    } catch (cause) {
      if (!isMountedRef.current || (cause instanceof DOMException && cause.name === 'AbortError')) return;
      dismissNotification(toastId);
      notifyError(
        cause,
        acceptedByWorker
          ? `No se pudo continuar el seguimiento — “${run.campaignName}”`
          : `No se pudo iniciar — “${run.campaignName}”`,
        10_000,
        `${toastId}-error`,
        { presentation: 'toast' }
      );
      if (acceptedByWorker) await revalidateRuns();
    } finally {
      if (controller && runStartTrackingRef.current.get(campaignKey) === controller) {
        runStartTrackingRef.current.delete(campaignKey);
      }
      clearActiveExecutionLaunch(optimisticRun.id, run.campaignId);
      if (!retainOptimisticRun) {
        setOptimisticRuns((prev) => prev.filter((r) => r.id !== optimisticRun.id));
      }
    }
  }, [
    clearActiveExecutionLaunch, dismissNotification, executionQueueConnected, navigateEntity,
    notifyError, notifyLoading, notifySuccess, notifyWarning, requestManualReason, revalidateRuns,
    runNavigation.id, setActiveExecutionLaunch, subscribeToExecutionQueue,
  ]);

  const columns = useMemo(
    () =>
      getCertificationExecutionColumns({
        onOpenRun: handleOpenRun,
        onOpenIncidents: run => handleOpenRun(run, 'incidents'),
        onExecuteCampaign: canRunAgain ? handleExecuteCampaign : undefined,
        executePolicyUnavailableReason,
        onOpenDeviations: canReadDeviations ? handleOpenDeviations : undefined,
        sort: runsQuery.sort,
        onSort: runsQuery.changeSort,
        timeZoneIanaId: runsQuery.displayTimeZone,
        executionLaunches,
      }),
    [runsQuery.sort, runsQuery.changeSort, runsQuery.displayTimeZone, executionLaunches,
      executePolicyUnavailableReason, handleExecuteCampaign, handleOpenDeviations, handleOpenRun, canRunAgain, canReadDeviations]
  );

  const statusFilterGroup = useMemo(
    () => ({
      id: 'status-filter',
      options: CERTIFICATION_EXECUTION_STATUS_FILTER_OPTIONS,
      value: runsQuery.statusFilter,
      onChange: runsQuery.setStatusFilter,
    }),
    [runsQuery.statusFilter, runsQuery.setStatusFilter]
  );

  const tableFilters = useMemo<TableFilterDefinition[]>(() => [
    {
      id: 'verification',
      label: 'Verificación',
      kind: 'single-select',
      value: runsQuery.verificationFilter,
      emptyValue: '',
      onValueChange: runsQuery.setVerificationFilter,
      options: [
        { value: 'verified', label: 'Verificada' },
        { value: 'unverified', label: 'Sin verificar' },
      ],
    },
    {
      id: 'deviations',
      label: 'Desvíos',
      kind: 'single-select',
      value: runsQuery.deviationsFilter,
      emptyValue: '',
      onValueChange: runsQuery.setDeviationsFilter,
      options: [
        { value: 'with', label: 'Con desvíos' },
        { value: 'without', label: 'Sin desvíos' },
      ],
    },
    {
      id: 'incidents',
      label: 'Incidencias',
      kind: 'single-select',
      value: runsQuery.incidentsFilter,
      emptyValue: '',
      onValueChange: runsQuery.setIncidentsFilter,
      options: [
        { value: 'with', label: 'Con incidencias' },
        { value: 'without', label: 'Sin incidencias' },
      ],
    },
  ], [
    runsQuery.verificationFilter,
    runsQuery.setVerificationFilter,
    runsQuery.deviationsFilter,
    runsQuery.setDeviationsFilter,
    runsQuery.incidentsFilter,
    runsQuery.setIncidentsFilter,
  ]);

  const rowGrouping = useMemo<DataTableRowGrouping<CampaignRunRow> | undefined>(() => {
    switch (groupingMode) {
      case 'mode':
        return {
          getRowType: resolveCertificationExecutionMode,
          groups: CAMPAIGN_EXECUTION_MODE_GROUPS,
        };
      case 'status':
        return {
          getRowType: resolveCertificationExecutionStatus,
          groups: CERTIFICATION_EXECUTION_STATUS_GROUPS,
        };
      case 'none':
        return undefined;
    }
  }, [groupingMode]);

  const reconciledRuns = useMemo<AnchoredCampaignRun[]>(() => {
    if (optimisticRuns.length === 0) return runsQuery.runs;

    const consumedRealRunIds = new Set<string>();
    const anchoredRuns = optimisticRuns.map((optimisticRun) => {
      const replacement = findRealRunReplacement(optimisticRun, runsQuery.runs)
        ?? optimisticRun.resolvedRun;
      if (replacement) {
        consumedRealRunIds.add(String(replacement.id));
        return { ...replacement, optimisticRowKey: optimisticRun.id };
      }
      return optimisticRun;
    });

    return [
      ...anchoredRuns,
      ...runsQuery.runs.filter((realRun) => !consumedRealRunIds.has(String(realRun.id))),
    ];
  }, [optimisticRuns, runsQuery.runs]);

  const locallyAnchoredRunCount = useMemo(() => optimisticRuns.filter(
    (optimisticRun) => !findRealRunReplacement(optimisticRun, runsQuery.runs)
  ).length, [optimisticRuns, runsQuery.runs]);

  useEffect(() => {
    setOptimisticRuns((current) => {
      let changed = false;
      const reconciled = current.map((optimisticRun) => {
        const replacement = findRealRunReplacement(optimisticRun, runsQuery.runs);
        if (!replacement || optimisticRun.resolvedRun === replacement) return optimisticRun;
        changed = true;
        return {
          ...optimisticRun,
          resolvedRun: replacement,
        };
      });
      return changed ? reconciled : current;
    });
  }, [runsQuery.runs]);

  const filteredRuns = useMemo(() => {
    const combined = reconciledRuns;

    if (runFilterId) {
      const listedRun = combined.find((run) => String(run.id) === runFilterId);
      const liveRun = runsQuery.filteredRun;
      const exactRun = listedRun && liveRun
        ? { ...listedRun, progress: selectNewestCertificationProgress(listedRun.progress ?? null, liveRun.progress) }
        : listedRun ?? liveRun;
      return exactRun ? [exactRun] : [];
    }

    if (!campaignFilterId) return combined;

    return combined.filter(
      (run) => String(run.campaignId) === campaignFilterId
    );
  }, [campaignFilterId, reconciledRuns, runFilterId, runsQuery.filteredRun]);

  const campaignFilterName = useMemo(() => {
    if (!campaignFilterId && !runFilterId) return '';
    if (navigationState?.campaignName) return navigationState.campaignName;

    return (
      runsQuery.runs.find(
        (run) => runFilterId
          ? String(run.id) === runFilterId
          : String(run.campaignId) === campaignFilterId
      )?.campaignName ?? 'Campaña'
    );
  }, [campaignFilterId, navigationState?.campaignName, runFilterId, runsQuery.runs]);

  const hasRouteFilter = Boolean(campaignFilterId || runFilterId);

  return (
    <PageContainer className='relative pt-0'>
      <SplitLayout<CampaignRunRow>
        pageHeader={
          <div className="flex flex-col gap-3 mb-2 pt-2 border-b border-soft pb-2">
            <PageHeader
              BorderBottom={false}
              title="Campañas ejecutadas"
              description="Historial de ejecuciones disponibles en el período seleccionado."
              icon={
                <UserCardIconBadge
                  icon={<PlayCircle size={20} />}
                  textColor="text-[#5088f6] h-[32px] w-[32px] p-[1px]"
                  bgColor="bg-[#e4eafd]"
                />
              }
              actions={
                <DateRangePillFilter
                  variant="segmented"
                  maxVisible={3}
                  mode={runsQuery.rangeMode}
                  from={runsQuery.range.from}
                  to={runsQuery.range.to}
                  onChange={runsQuery.setRange}
                  getPresetRange={runsQuery.getPresetRange}
                />
              }
            />
            <div className="px-2">
              <CertificationExecutionsKPIs
                kpis={runsQuery.dashboardKpis}
                executionKpis={runsQuery.kpis}
                hasFilters={Boolean(
                  runsQuery.search
                  || runsQuery.statusFilter !== 'all'
                  || runsQuery.verificationFilter
                  || runsQuery.deviationsFilter
                  || runsQuery.incidentsFilter
                  || hasRouteFilter
                )}
                isLoading={(runsQuery.loading || runsQuery.kpisLoading) && runsQuery.runs.length === 0}
              />
            </div>
          </div>
        }
        breadcrumbActionsSlot={
          <CatalogReportExportAction
            reportCode="LIST_CERTIFICATION_RUNS"
            title="Listado de Campañas ejecutadas"
            columns={certificationRunListColumns}
            total={hasRouteFilter ? filteredRuns.length : runsQuery.totalCount + locallyAnchoredRunCount}
            loading={runsQuery.loading || runsQuery.filteredRunLoading}
            filters={{
              search: runsQuery.search.trim(),
              status: runsQuery.statusFilter === 'all' ? '' : runsQuery.statusFilter,
              campaignId: campaignFilterId ?? '',
              runId: runFilterId ?? '',
              sortBy: runsQuery.sort?.field ?? 'startedAt',
              sortDir: runsQuery.sort?.direction ?? 'desc',
            }}
          />
        }

        rows={filteredRuns}
        columns={columns}
        manager={modalManager}
        getRowId={certificationRunTableRowId}
        getRowClassName={({ row }) =>
          row.isOptimistic ? 'opacity-60 pointer-events-none select-none bg-muted/20' : ''
        }
        onRowClick={(row) => (row.isOptimistic ? false : undefined)}
        onSelect={(run) => {
          if (run) {
            if (String(runNavigation.id ?? '') !== String(run.id)) handleOpenRun(run);
            return;
          }
          if (runNavigation.id) {
            navigateEntity({
              strategy: 'state',
              selection: [['runId', null], ['runTab', null], ['certificationItemId', null], ['viewId', null], ['id', null]],
              detailHistory: {
                scope: RUN_DETAIL_HISTORY_SCOPE,
                open: false,
                currentOpen: true,
              },
            });
          }
        }}
        rowGrouping={rowGrouping}
        getItemTitle={(row) => row.campaignName}
        editTitle={modalManager.selectedItem?.campaignName ?? 'Campaña ejecutada'}
        total={hasRouteFilter ? filteredRuns.length : runsQuery.totalCount + locallyAnchoredRunCount}
        page={runsQuery.page}
        expandedMaxWidth="full"
        pageSize={runsQuery.pageSize}
        loading={runsQuery.loading || runsQuery.filteredRunLoading}
        onPageChange={runsQuery.onPageChange}
        hasActiveFilters={Boolean(
          runsQuery.search
          || runsQuery.statusFilter !== 'all'
          || runsQuery.verificationFilter
          || runsQuery.deviationsFilter
          || runsQuery.incidentsFilter
          || hasRouteFilter
        )}
        onClearFilters={() => {
          runsQuery.clearFilters();
          if (hasRouteFilter) clearCampaignFilter();
        }}
        searchSlot={
          <SearchInput
            value={runsQuery.search}
            onSearchChange={runsQuery.setSearch}
            placeholder="Buscar campaña ejecutada..."
          />
        }
        filterSlot={
          <div className="flex flex-wrap items-center gap-2">
            <PillGroup groups={statusFilterGroup} maxVisible={3} wrap={false} />
            <TableFilters filters={tableFilters} />
            {hasRouteFilter && (
              <RemovableFilterPill
                label={runFilterId ? 'Ejecución' : 'Campaña'}
                value={`${campaignFilterName} · ${filteredRuns.length}`}
                title={runFilterId ? `${campaignFilterName} · ${runFilterId}` : campaignFilterName}
                removeLabel={runFilterId ? 'Quitar filtro de ejecución' : 'Quitar filtro de campaña'}
                onRemove={clearCampaignFilter}
              />
            )}
          </div>
        }
        actionsSlot={
          <div className="flex items-center gap-1.5">
            <DataTableGroupingControl
              value={groupingMode}
              options={CAMPAIGN_GROUPING_OPTIONS}
              onChange={setGroupingMode}
            />
            <RefreshButton
              onRefresh={runsQuery.refresh}
              loading={runsQuery.loading}
            />
          </div>
        }
        layoutMode="fullscreen"
        editSlot={(run: CampaignRunRow) => (
          <CertificationRunDetailView
            runId={run?.id ?? modalManager.selectedId!}
            initialTab={navigationState?.runTab}
            initialItemId={navigationState?.certificationItemId}
            onClose={() => {
              void modalManager.closeModal();
            }}
            ianaTimeZone={runsQuery.displayTimeZone}
          />
        )}
      />
    </PageContainer>
  );
}
