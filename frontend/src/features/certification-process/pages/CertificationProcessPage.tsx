import { useResourcePermission } from '@/features/auth/AuthContext';
import { useEffect, useLayoutEffect, useMemo, useRef, useState } from 'react';
import { useLocation } from 'react-router-dom';
import { ArrowLeft, PlayCircle } from 'lucide-react';
import { cn } from '@/lib/utils';
import { ApiError } from '@/services/api';
import { UserCardIconBadge } from '@/components/svgIcon/svgIcon';
import { PageContainer } from '@/shared/ui/PageContainer/PageContainer';
import { PageHeader } from '@/shared/ui/PageHeader/PageHeader';
import { useDisplayTimeZone } from '@/services/displayTimeZone';
import { RefreshButton } from '@/shared/ui/Buttons/RefreshButton';
import { PillGroup } from '@/shared/ui/FilterBar/PillGroup';
import { SearchInput } from '@/shared/ui/Inputs/ExpandableSearchInput';
import {
  DataTableGroupingControl,
  type DataTableRowGrouping,
} from '@/shared/ui/DataTable';
import { DetailActions, SplitHeaderButton } from '@/shared/ui/SplitLayout/SplitHeaderButton';
import { SplitLayout } from '@/shared/ui/SplitLayout/SplitLayout';
import { useModalManager } from '@/shared/ui/SplitLayout/useModalManager';
import { UiTooltip } from '@/components/tooltip/tooltip';
import { useToastNotification } from '@/shared/hooks/useToastNotification';
import {
  resolveEntityNavigation,
  stripEntitySelectionState,
  type EntityNavigationIntent,
} from '@/shared/hooks/entityNavigation';
import { useEntityNavigation } from '@/shared/hooks/useEntityNavigation';
import { useModalSelection } from '@/shared/hooks/useModalSelection';
import {
  useExecutionQueueRealtime,
  useExecutionQueueRealtimeConnected,
} from '@/shared/governed-operations/ExecutionQueueRealtimeProvider';
import { createDeletionToastMessages } from '@/shared/deletion';
import { getAccessApprovalPolicy } from '@/features/access-approval-policy/api/accessApprovalPolicyRepository';
import { useActionExecutionPolicy } from '@/features/access-approval-policy/hooks/useActionExecutionPolicy';
import { confirmOperationReason } from '@/shared/governed-operations/confirmOperationReason';
import { governedDeleteResultFeedback } from '@/features/access-approval-policy/domain/actionExecutionPolicyDecision';
import { hasActiveGovernedEntityWork } from '@/shared/governed-operations/governedEntityState';
import type { EntityId } from '@/shared/entityId';

import {
  CERTIFICATION_CAMPAIGN_STATUSES,
  CERTIFICATION_CAMPAIGN_STATUS_FILTER_OPTIONS,
  resolveCampaignExecutionMode,
  type CampaignRow,
  type PreviewResponse,
} from '../certificationProcessModel';
import { CertificationProcessForm } from '../components/form/CertificationProcessForm';
import { CertificationProcessPreviewView } from '../components/preview/CertificationProcessPreviewView';
import {
  getCampaignColumns,
  type CampaignExecutionLaunchPresentation,
} from '../components/table/campaignTableColumns';
import { CAMPAIGN_EXECUTION_MODE_GROUPS } from '../components/table/campaignExecutionModeGroups';
import { CAMPAIGN_STATUS_GROUPS, resolveCampaignStatusGroup } from '../components/table/campaignStatusGroups';
import { hasStartedLiveCertificationExecution } from '../domain/campaignDisplayStatus';

import {
  CAMPAIGN_GROUPING_OPTIONS,
  type CampaignGroupingMode,
} from '../components/table/campaignGroupingOptions';
import type { CertificationFormState } from '../domain/certificationDraftMapper';
import { useCertificationCampaignMutations } from '../hooks/useCertificationCampaignMutations';
import { useCertificationManualExecutionReason } from '../hooks/useCertificationManualExecutionReason';
import type { CertificationProcessCompletion } from '../hooks/useCertificationProcessForm';
import { useCertificationCampaignsQuery } from '../hooks/useCertificationCampaignsQuery';
import { useCertificationScheduleMutations } from '../hooks/useCertificationScheduleMutations';
import { useCertificationRunControlMutation } from '../hooks/useCertificationRunControlMutation';
import { useCertificationExecutionRefresh } from '../hooks/useCertificationExecutionRefresh';
import type { OperationResponse } from '../services/certificationProcessApi';
import { certificationExecutionsApi } from '../services/certificationExecutionsApi';
import { waitForCertificationRun } from '../services/certificationExecutionStartTracker';
import type {
  CertificationCampaignQueueResponseDto,
  ExecutionQueueItemReferenceDto,
} from '../domain/certificationExecution.types';
import { ScheduleCampaignDialog } from '../components/scheduling/ScheduleCampaignDialog';
import { ReprogramCampaignDialog } from '../components/scheduling/ReprogramCampaignDialog';
import {
  ReprogramRecurrenceDialog,
  PromptReasonDialog,
} from '../components/scheduling/CampaignRecurrenceActions';
import type { ReprogramRecurrenceRequest } from '../services/certificationScheduleApi';
import { CatalogReportExportAction } from '@/features/reports-catalog/components/CatalogReportExportAction';
import { certificationCampaignListColumns } from '@/features/reports-catalog/report-columns/governanceAndCertificationListColumns';

export interface CertificationProcessPageProps {
  pageSize?: number;
  initialCreate?: boolean;
  initialEditId?: string | null;
  initialCloneId?: string | null;
  initialViewId?: string | null;
}

const CAMPAIGN_SELECTION_STATE_KEYS = [
  'isCreating',
  'create',
  'editId',
  'edit',
  'cloneId',
  'clone',
  'viewId',
  'campaignId',
  'id',
  'mode',
] as const;
const CAMPAIGN_DETAIL_HISTORY_SCOPE = 'certification-process:campaign';

interface ExecutionLaunchFeedback extends CampaignExecutionLaunchPresentation {
  toastMessage: string;
  failed: boolean;
}

interface ActiveExecutionLaunch extends CampaignExecutionLaunchPresentation {
  campaignName: string;
}

function normalizeQueueStatus(status: string): string {
  return status.trim().replace(/[\s_-]/g, '').toLowerCase();
}

function queueItemFromResponse(
  response: OperationResponse | CertificationCampaignQueueResponseDto
): ExecutionQueueItemReferenceDto | null {
  if ('queueItem' in response) return response.queueItem;
  return response.job ?? null;
}

function executionLaunchFeedback(
  campaignId: CampaignRow['id'],
  queueItem: ExecutionQueueItemReferenceDto
): ExecutionLaunchFeedback {
  const status = normalizeQueueStatus(queueItem.status);
  const percentage = Number.isFinite(queueItem.progressPercent)
    ? ` · ${Math.max(0, Math.min(100, Math.round(queueItem.progressPercent ?? 0)))}%`
    : '';
  const detail = queueItem.progressMessage?.trim();
  const livePresentation = {
    queueItemId: queueItem.id,
    progressPercent: Math.max(0, Math.min(100, Math.round(queueItem.progressPercent ?? 0))),
    progressMessage: detail || undefined,
    progressStatus: queueItem.status,
  };

  if (status === 'running' || status === 'processing') {
    return {
      campaignId,
      ...livePresentation,
      label: `Procesando${percentage}`,
      toastMessage: detail || `El worker está procesando la ejecución${percentage}. Se abrirá automáticamente.`,
      failed: false,
    };
  }
  if (status.startsWith('completed') || status === 'succeeded') {
    return {
      campaignId,
      ...livePresentation,
      label: 'Preparando apertura',
      toastMessage: 'El worker finalizó. Estamos preparando la ejecución para abrirla.',
      failed: false,
    };
  }
  if (status === 'retry') {
    const attempt = queueItem.attempts
      ? ` · intento ${queueItem.attempts}${queueItem.maxAttempts ? `/${queueItem.maxAttempts}` : ''}`
      : '';
    return {
      campaignId,
      ...livePresentation,
      label: `Reintentando${attempt}`,
      toastMessage: detail || 'El worker reintentará la ejecución. La apertura automática sigue activa.',
      failed: false,
    };
  }
  if (status === 'paused') {
    return {
      campaignId,
      ...livePresentation,
      label: 'Pausada en el worker',
      toastMessage: detail || 'La ejecución está pausada en el worker. Seguimos esperando una actualización.',
      failed: false,
    };
  }
  if (status === 'failed' || status === 'cancelled' || status === 'canceled' || status === 'rejected') {
    return {
      campaignId,
      ...livePresentation,
      label: status === 'failed' ? 'Falló en el worker' : 'Cancelada',
      toastMessage: queueItem.errorMessage || detail || 'La ejecución no pudo iniciarse.',
      failed: true,
    };
  }

  const waitingForResource = Boolean(queueItem.waitingForResource || queueItem.waitingReasonCode);
  return {
    campaignId,
    ...livePresentation,
    label: waitingForResource ? 'Esperando recurso' : 'En cola',
    toastMessage: detail || (waitingForResource
      ? 'El worker está esperando un recurso. Se abrirá cuando la ejecución comience.'
      : 'La ejecución está en cola. Se abrirá automáticamente cuando el worker la publique.'),
    failed: false,
  };
}

/**
 * Pantalla principal de Procesos de Certificación (/certification-process).
 * Gestión y parametrización de campañas mediante SplitLayout y Wizard fullscreen integrado.
 */
export function CertificationProcessPage(props: CertificationProcessPageProps) {
  const canRead = useResourcePermission('CertificationCampaign.Read');
  if (!canRead) return <PageContainer><p role="status">No tenés permiso para consultar Procesos de certificación.</p></PageContainer>;
  return <CertificationProcessContent {...props} />;
}

function CertificationProcessContent({
  pageSize = 10,
  initialCreate = false,
  initialEditId = null,
  initialCloneId = null,
  initialViewId = null,
}: CertificationProcessPageProps) {
  const canCreate = useResourcePermission('CertificationCampaign.Create');
  const canEdit = useResourcePermission('CertificationCampaign.UpdateAttributes');
  const canDelete = useResourcePermission('CertificationCampaign.Delete');
  const canSchedule = useResourcePermission('CertificationCampaign.Schedule');
  const canCancelSchedule = useResourcePermission('CertificationCampaign.CancelSchedule');
  const canPauseSchedule = useResourcePermission('CertificationCampaign.PauseSchedule');
  const canResumeSchedule = useResourcePermission('CertificationCampaign.ResumeSchedule');
  const canRunDraft = useResourcePermission('CertificationCampaign.RunManually');
  const canReadRuns = useResourcePermission('CertificationCampaignRun.Read');
  const canRunAgain = useResourcePermission('CertificationCampaignRun.ExecuteAgain');
  const canPauseRun = useResourcePermission('CertificationCampaignRun.Pause');
  const canResumeRun = useResourcePermission('CertificationCampaignRun.Resume');
  const canCancelRun = useResourcePermission('CertificationCampaignRun.Cancel');
  const location = useLocation();
  const navigateEntity = useEntityNavigation();

  const navState = location.state as {
    isCreating?: boolean;
    create?: boolean;
    editId?: string;
    edit?: string;
    cloneId?: string;
    clone?: string;
    viewId?: string;
    campaignId?: string;
    id?: string;
    mode?: 'create' | 'edit' | 'clone';
  } | null;

  type CampaignNavigationMode = 'create' | 'edit' | 'clone';
  const stateNavigation: EntityNavigationIntent<CampaignNavigationMode> | null = canCreate && navState?.mode === 'create'
    ? { id: null, mode: 'create' as const }
    : navState?.campaignId && (navState.mode === 'edit' || navState.mode === 'clone')
      ? { id: navState.campaignId, mode: navState.mode }
      : null;
  const legacyNavigation = useMemo(() => {
    if (initialCreate || navState?.isCreating || navState?.create) {
      return { id: null, mode: 'create' as CampaignNavigationMode };
    }
    const cloneId = initialCloneId || navState?.cloneId || navState?.clone;
    if (cloneId) return { id: cloneId, mode: 'clone' as CampaignNavigationMode };
    const editId = initialEditId || navState?.editId || navState?.edit;
    if (editId) return { id: editId, mode: 'edit' as CampaignNavigationMode };
    const viewId = initialViewId || navState?.viewId || navState?.campaignId || navState?.id;
    return viewId ? { id: viewId, mode: 'edit' as CampaignNavigationMode } : null;
  }, [initialCloneId, initialCreate, initialEditId, initialViewId, navState]);
  const campaignNavigation = resolveEntityNavigation<CampaignNavigationMode>({
    state: stateNavigation,
    legacyState: stateNavigation ? null : legacyNavigation,
  });
  const hasOpenCampaignDetail = campaignNavigation.mode !== null;

  const modalManager = useModalManager<CampaignRow>();
  const [executionLaunches, setExecutionLaunches] = useState<Record<string, ActiveExecutionLaunch>>({});
  const campaignsQuery = useCertificationCampaignsQuery({ executionLaunches, initialPageSize: pageSize,
    contextIds: [campaignNavigation.id, modalManager.selectedId] });
  const [groupingMode, setGroupingMode] = useState<CampaignGroupingMode>('status');
  const mutations = useCertificationCampaignMutations();
  const scheduleReasonPolicy = useActionExecutionPolicy({ entityType: 'CertificationCampaign', operationType: 'Schedule' });
  const { createReasonPolicy, runReasonPolicy, requestManualReason } = useCertificationManualExecutionReason();
  const deleteReasonPolicy = useActionExecutionPolicy({ entityType: 'CertificationCampaign', operationType: 'Delete' });
  const pauseScheduleReasonPolicy = useActionExecutionPolicy({ entityType: 'CertificationCampaign', operationType: 'PauseSchedule' });
  const resumeScheduleReasonPolicy = useActionExecutionPolicy({ entityType: 'CertificationCampaign', operationType: 'ResumeSchedule' });
  const cancelScheduleReasonPolicy = useActionExecutionPolicy({ entityType: 'CertificationCampaign', operationType: 'CancelSchedule' });
  const scheduleMutations = useCertificationScheduleMutations();
  const runControlMutation = useCertificationRunControlMutation();
  useCertificationExecutionRefresh();
  const subscribeToExecutionQueue = useExecutionQueueRealtime();
  const executionQueueConnected = useExecutionQueueRealtimeConnected();
  const timeZoneIanaId = useDisplayTimeZone();
  const [formMode, setFormMode] = useState<'edit' | 'clone'>('edit');
  const previousModalOpenRef = useRef(false);
  const createNavigationManagedRef = useRef(false);
  const isMountedRef = useRef(false);
  const runStartTrackingRef = useRef<Map<string, AbortController>>(new Map());
  const campaignRunningSignalsRef = useRef<Map<string, (runId: EntityId | null) => void>>(new Map());
  const activeExecutionLaunchKeysRef = useRef<Set<string>>(new Set());
  const executionLaunchToastIdsRef = useRef<Set<string>>(new Set());
  const executionLaunchesRef = useRef<Record<string, ActiveExecutionLaunch>>({});
  const automaticOpenCampaignIdRef = useRef<string | null>(null);
  const [isLaunching, setIsLaunching] = useState(false);
  const [previewState, setPreviewState] = useState<{
    isOpen: boolean;
    data: PreviewResponse | null;
    formState: CertificationFormState | null;
    onLaunch: (() => Promise<boolean>) | null;
  }>({ isOpen: false, data: null, formState: null, onLaunch: null });

  // La vista previa pertenece a esta apertura y modo de la campaña. Limpiarla
  // antes de pintar evita mostrar el universo anterior al navegar a otra ficha.
  useLayoutEffect(() => {
    setPreviewState(current => current.data === null && !current.isOpen
      ? current
      : { isOpen: false, data: null, formState: null, onLaunch: null });
  }, [modalManager.selectedId, modalManager.isCreating, formMode]);

  // Estados de diálogos de scheduling
  const [scheduleTarget, setScheduleTarget] = useState<CampaignRow | null>(null);
  const [reprogramTarget, setReprogramTarget] = useState<CampaignRow | null>(null);
  const [reprogramRecurrenceTarget, setReprogramRecurrenceTarget] = useState<CampaignRow | null>(null);
  const [promptTarget, setPromptTarget] = useState<{
    campaign: CampaignRow;
    action: 'cancelSchedule' | 'pauseRecurrence' | 'resumeRecurrence' | 'cancelRecurrence'
    | 'pauseExecution' | 'resumeExecution' | 'cancelExecution';
    maxLength?: number;
    title: string;
    confirmLabel: string;
    placeholder: string;
  } | null>(null);

  useEffect(() => {
    if (campaignNavigation.source !== 'legacy-state' || !campaignNavigation.mode) return;
    navigateEntity({
      strategy: 'state',
      selection: [
        ['campaignId', campaignNavigation.mode === 'create' ? null : campaignNavigation.id],
        ['mode', campaignNavigation.mode],
        ['create', null],
        ['edit', null],
        ['editId', null],
        ['clone', null],
        ['cloneId', null],
        ['viewId', null],
      ],
      detailHistory: {
        scope: CAMPAIGN_DETAIL_HISTORY_SCOPE,
        open: true,
        currentOpen: true,
        closeBehavior: 'replace',
      },
    }, {
      replace: true,
      state: stripEntitySelectionState(location.state, CAMPAIGN_SELECTION_STATE_KEYS),
    });
  }, [
    campaignNavigation.id,
    campaignNavigation.mode,
    campaignNavigation.source,
    location.state,
    navigateEntity,
  ]);

  useEffect(() => {
    if (campaignNavigation.source === 'state' && campaignNavigation.mode === 'create') {
      createNavigationManagedRef.current = true;
      const isClosing = previousModalOpenRef.current && !modalManager.isOpen;
      if (!modalManager.isCreating && !isClosing) {
        void modalManager.openModal();
      }
      return;
    }

    if (createNavigationManagedRef.current) {
      createNavigationManagedRef.current = false;
      if (modalManager.isCreating) {
        void modalManager.closeModal();
        return;
      }
    }

    if (campaignNavigation.source !== 'state') return;
    if (campaignNavigation.mode === 'clone') setFormMode('clone');
    if (campaignNavigation.mode === 'edit') setFormMode('edit');
  }, [campaignNavigation.mode, campaignNavigation.source, modalManager]);

  const selectionManager = useMemo(() => ({
    isOpen: modalManager.isOpen,
    openViewById: (id: EntityId) => {
      const campaign = campaignsQuery.allCampaigns.find(
        item => String(item.id) === String(id),
      );
      if (!campaign) return Promise.resolve(false);
      return modalManager.openView(campaign);
    },
    openEditById: (id: EntityId) => {
      const campaign = campaignsQuery.allCampaigns.find(
        item => String(item.id) === String(id),
      );
      if (!campaign) return Promise.resolve(false);
      if (
        modalManager.isEditing
        && String(modalManager.selectedId) === String(id)
        && String(modalManager.selectedItem?.id) === String(id)
      ) {
        return Promise.resolve(true);
      }
      return modalManager.openEdit(campaign);
    },
    closeModal: modalManager.closeModal,
  }), [campaignsQuery.allCampaigns, modalManager]);

  useModalSelection({
    manager: selectionManager,
    id: campaignNavigation.source === 'state' && campaignNavigation.mode !== 'create'
      ? campaignNavigation.id
      : null,
    mode: campaignNavigation.source === 'state' && (campaignNavigation.mode === 'edit' || campaignNavigation.mode === 'clone')
      ? 'edit'
      : null,
    ready: !campaignsQuery.loading,
    closeWhenUnselected: true,
  });

  useEffect(() => {
    const wasOpen = previousModalOpenRef.current;
    previousModalOpenRef.current = modalManager.isOpen;

    if (!wasOpen && modalManager.isCreating && campaignNavigation.source === null) {
      navigateEntity({
        strategy: 'state',
        selection: [['campaignId', null], ['mode', 'create']],
        detailHistory: {
          scope: CAMPAIGN_DETAIL_HISTORY_SCOPE,
          open: true,
          currentOpen: false,
        },
      });
      return;
    }

    if (wasOpen && !modalManager.isOpen && campaignNavigation.source === 'state') {
      navigateEntity({
        strategy: 'state',
        selection: [['campaignId', null], ['mode', null]],
        detailHistory: {
          scope: CAMPAIGN_DETAIL_HISTORY_SCOPE,
          open: false,
          currentOpen: true,
        },
      });
    }
  }, [campaignNavigation.source, modalManager.isCreating, modalManager.isOpen, navigateEntity]);

  const handleCloseAll = () => {
    setPreviewState({ isOpen: false, data: null, formState: null, onLaunch: null });
    void modalManager.closeModal();
  };

  const navigateToCampaignExecutions = (
    campaign: Pick<CampaignRow, 'id' | 'name'>,
    runId?: EntityId,
  ) => {
    navigateEntity({
      strategy: 'state',
      pathname: '/certification-campaigns',
      preserveCurrentSearch: false,
      selection: [
        ['filterCampaignId', runId ? null : campaign.id],
        ['filterRunId', runId ?? null],
        ['campaignName', campaign.name],
        ['campaignId', null],
        ['runId', null],
      ],
    });
  };

  const handleFormComplete = async (completion?: CertificationProcessCompletion) => {
    if (completion?.executionMode !== 'RunNow') {
      handleCloseAll();
      return;
    }

    const { campaign, job, governedTask, startedAfter } = completion;
    const campaignKey = String(campaign.id);
    const toastId = `certification-execution-launch-${campaign.id}`;
    if (!job && !governedTask) {
      notifyError(
        'La campaña fue creada, pero el backend no devolvió el identificador del trabajo en cola.',
        `No se puede seguir la ejecución — “${campaign.name}”`,
        8_000,
        toastId,
        { presentation: 'toast' }
      );
      return;
    }

    runStartTrackingRef.current.get(campaignKey)?.abort();
    const controller = new AbortController();
    runStartTrackingRef.current.set(campaignKey, controller);
    executionLaunchToastIdsRef.current.add(toastId);
    const runAvailabilitySignal = new Promise<EntityId | null>((resolve) => {
      campaignRunningSignalsRef.current.set(campaignKey, resolve);
    });

    try {
      const trackingResult = await waitForCertificationRun(campaign.id, startedAfter, {
        queueItemId: job?.id,
        initialQueueItem: job ?? undefined,
        subscribe: subscribeToExecutionQueue,
        realtimeConnected: executionQueueConnected,
        runAvailabilitySignal,
        signal: controller.signal,
      });
      if (!isMountedRef.current) return;

      if (trackingResult.status === 'failed') {
        notifyError(
          trackingResult.message,
          `No se pudo iniciar — “${campaign.name}”`,
          8_000,
          toastId,
          { presentation: 'toast' }
        );
        return;
      }

      if (trackingResult.status === 'timeout') {
        notifyWarning(
          job
            ? `La ejecución continúa en el worker — “${campaign.name}”`
            : `La solicitud todavía no publicó una ejecución — “${campaign.name}”`,
          'Todavía no existe una ejecución consultable. El formulario permanecerá abierto para evitar navegar hacia una lista vacía.',
          10_000,
          toastId
        );
        return;
      }

      await mutations.reconcileExecutionLaunch();
      if (!isMountedRef.current) return;
      navigateToCampaignExecutions(campaign, trackingResult.runId);
    } catch (cause) {
      if (!isMountedRef.current || (cause instanceof DOMException && cause.name === 'AbortError')) return;
      notifyError(
        cause,
        `No se pudo continuar el seguimiento — “${campaign.name}”`,
        8_000,
        toastId,
        { presentation: 'toast' }
      );
    } finally {
      if (runStartTrackingRef.current.get(campaignKey) === controller) {
        runStartTrackingRef.current.delete(campaignKey);
      }
      campaignRunningSignalsRef.current.delete(campaignKey);
    }
  };

  const handleLaunchFromPreview = async () => {
    if (!previewState.onLaunch) return;

    setIsLaunching(true);
    try {
      await previewState.onLaunch();
    } finally {
      setIsLaunching(false);
    }
  };

  const {
    notifyPromise,
    notifyLoading,
    notifySuccess,
    notifyError,
    notifyWarning,
    notifyInformation,
    dismissNotification,
  } = useToastNotification();

  useEffect(() => {
    if (
      campaignsQuery.loading
      || campaignNavigation.source !== 'state'
      || campaignNavigation.mode === 'create'
      || !campaignNavigation.id
    ) {
      return;
    }
    const exists = campaignsQuery.allCampaigns.some(
      campaign => String(campaign.id) === String(campaignNavigation.id),
    );
    if (exists) return;

    notifyError('La campaña seleccionada no existe o ya no está disponible.');
    navigateEntity({
      strategy: 'state',
      selection: [['campaignId', null], ['mode', null]],
      detailHistory: {
        scope: CAMPAIGN_DETAIL_HISTORY_SCOPE,
        open: false,
        currentOpen: true,
        closeBehavior: 'replace',
      },
    });
  }, [
    campaignNavigation.id,
    campaignNavigation.mode,
    campaignNavigation.source,
    campaignsQuery.allCampaigns,
    campaignsQuery.loading,
    navigateEntity,
    notifyError,
  ]);

  useEffect(() => {
    isMountedRef.current = true;
    return () => {
      isMountedRef.current = false;
      automaticOpenCampaignIdRef.current = null;
      for (const controller of runStartTrackingRef.current.values()) controller.abort();
      for (const toastId of executionLaunchToastIdsRef.current) dismissNotification(toastId);
      runStartTrackingRef.current.clear();
      campaignRunningSignalsRef.current.clear();
      activeExecutionLaunchKeysRef.current.clear();
      executionLaunchToastIdsRef.current.clear();
    };
  }, [dismissNotification]);

  useEffect(() => {
    for (const campaign of campaignsQuery.allCampaigns) {
      if (!hasStartedLiveCertificationExecution(campaign)) continue;
      const key = String(campaign.id);
      const signal = campaignRunningSignalsRef.current.get(key);
      if (!signal) continue;
      campaignRunningSignalsRef.current.delete(key);
      signal(campaign.activeRunId ?? null);
    }
  }, [campaignsQuery.allCampaigns]);

  const setActiveExecutionLaunch = (
    row: CampaignRow,
    presentation: CampaignExecutionLaunchPresentation
  ) => {
    if (!isMountedRef.current) return;
    const key = String(row.id);
    const launch: ActiveExecutionLaunch = {
      ...presentation,
      campaignName: row.name,
    };
    executionLaunchesRef.current = {
      ...executionLaunchesRef.current,
      [key]: launch,
    };
    setExecutionLaunches(executionLaunchesRef.current);
  };

  const clearActiveExecutionLaunch = (campaignId: CampaignRow['id']) => {
    const key = String(campaignId);
    const remaining = { ...executionLaunchesRef.current };
    delete remaining[key];
    executionLaunchesRef.current = remaining;
    if (isMountedRef.current) setExecutionLaunches(remaining);
    activeExecutionLaunchKeysRef.current.delete(key);
  };

  useEffect(() => {
    let changed = false;
    const remaining = { ...executionLaunchesRef.current };
    for (const campaign of campaignsQuery.allCampaigns) {
      const key = String(campaign.id);
      if (
        !remaining[key]
        || !hasStartedLiveCertificationExecution(campaign)
      ) continue;

      // Desde este punto el backend ya publicó el run real. La fila deja de
      // depender del estado transitorio del despacho y muestra exclusivamente
      // el progreso autoritativo de la ejecución.
      delete remaining[key];
      activeExecutionLaunchKeysRef.current.delete(key);
      changed = true;
    }
    if (!changed) return;
    executionLaunchesRef.current = remaining;
    setExecutionLaunches(remaining);
  }, [campaignsQuery.allCampaigns]);

  const cancelAutomaticOpening = (row: CampaignRow, toastId: string) => {
    const key = String(row.id);
    if (automaticOpenCampaignIdRef.current !== key) return;

    automaticOpenCampaignIdRef.current = null;
    setActiveExecutionLaunch(row, {
      campaignId: row.id,
      label: '',
      showTransientStatus: false,
    });
    notifyInformation(
      'Apertura automática desactivada',
      `“${row.name}” continúa ejecutándose en el worker. Podés seguir su estado desde la tabla.`,
      8_000,
      toastId
    );
  };

  const automaticOpenAction = (row: CampaignRow, toastId: string) => ({
    label: 'Cancelar apertura automática',
    onClick: () => cancelAutomaticOpening(row, toastId),
  });

  const handleDelete = async (row: CampaignRow) => {
    if (row.canManage === false || !row.canDelete) return;
    let mode: 'Immediate' | 'Governed' = 'Governed';
    let requiredApprovalCount = 0;
    try {
      const policy = await getAccessApprovalPolicy();
      const deletePolicy = policy.actionPolicies.find(
        (item) =>
          item.entityType === 'CertificationCampaign' &&
          item.operationType === 'Delete'
      );
      mode = deletePolicy?.mode === 'Immediate' ? 'Immediate' : 'Governed';
      requiredApprovalCount = Math.max(0, deletePolicy?.requiredApprovalCount ?? 0);
    } catch {
      // La ausencia temporal de la política conserva la opción segura gobernada.
    }
    const requiresApproval = mode === 'Governed' && requiredApprovalCount > 0;
    if (!deleteReasonPolicy.isReady || !deleteReasonPolicy.operationReasonMode) return;
    const operationReason = await confirmOperationReason('edit', {
      mode: deleteReasonPolicy.operationReasonMode,
      requiredByApproval: deleteReasonPolicy.operationReasonRequiredByApproval === true,
    }, '', () => { }, {
      title: 'Eliminar campaña de certificación',
      message: mode === 'Governed' ? requiresApproval
        ? `Se solicitará eliminar la campaña ${row.name}. Requiere ${requiredApprovalCount} aprobación(es) y seguirá vigente hasta que el Worker aplique la tarea.`
        : `Se solicitará eliminar la campaña ${row.name} sin aprobación. Seguirá vigente hasta que el Worker aplique la tarea.`
        : `Se eliminará lógicamente la campaña ${row.name} de forma inmediata.`,
      confirmLabel: 'Eliminar',
    });
    if (operationReason === null) return;
    try {
      await notifyPromise(
        mutations.deleteMutation.mutateAsync({ campaignId: row.id, operationReason }),
        createDeletionToastMessages<Record<string, unknown>>({
          mode,
          entityPhrase: 'la campaña de certificación',
          entityName: 'campaña de certificación',
          itemName: row.name,
          successMessage: (result) =>
            governedDeleteResultFeedback(
              result,
              `la campaña de certificación "${row.name}"`
            ).message,
        }),
        { presentation: 'toast' }
      );
    } catch {
      // La notificación transitoria ya informa el error de la mutación.
    }
  };

  const handleExecute = async (row: CampaignRow) => {
    const campaignKey = String(row.id);
    if (
      activeExecutionLaunchKeysRef.current.has(campaignKey)
      || hasActiveGovernedEntityWork(row)
      || row.status === CERTIFICATION_CAMPAIGN_STATUSES.Running
    ) return;

    const reason = await requestManualReason(
      row.name,
      row.status === CERTIFICATION_CAMPAIGN_STATUSES.Draft,
    );
    if (reason === null) return;

    activeExecutionLaunchKeysRef.current.add(campaignKey);
    const previousAutomaticOpenKey = automaticOpenCampaignIdRef.current;
    automaticOpenCampaignIdRef.current = campaignKey;
    if (previousAutomaticOpenKey && previousAutomaticOpenKey !== campaignKey) {
      const previousLaunch = executionLaunchesRef.current[previousAutomaticOpenKey];
      if (previousLaunch) {
        notifyInformation(
          `Continúa en segundo plano — “${previousLaunch.campaignName}”`,
          'Se cancelo la apertura automatica de la campaña de certificación.',
          6_000,
          `certification-execution-launch-${previousLaunch.campaignId}`
        );
      }
    }

    const startedAfter = new Date(Date.now() - 5_000);
    const runAvailabilitySignal = new Promise<EntityId | null>((resolve) => {
      campaignRunningSignalsRef.current.set(campaignKey, resolve);
    });
    const toastId = `certification-execution-launch-${row.id}`;
    executionLaunchToastIdsRef.current.add(toastId);
    let acceptedByWorker = false;
    let preserveLaunchUntilActiveRun = false;
    let controller: AbortController | null = null;
    setActiveExecutionLaunch(row, {
      campaignId: row.id,
      label: 'En cola',
      showTransientStatus: true,
      progressPercent: 0,
      progressMessage: 'La ejecución está en cola.',
      progressStatus: 'Queued',
    });
    notifyLoading(
      `En cola. Se abrirá automáticamente cuando la ejecución esté disponible. — “${row.name}”`,
      190_000,
      toastId,
      automaticOpenAction(row, toastId)
    );

    try {
      let response: OperationResponse | CertificationCampaignQueueResponseDto;
      if (row.status === CERTIFICATION_CAMPAIGN_STATUSES.Draft) {
        response = await mutations.activateDraftMutation.mutateAsync({
          campaignId: row.id,
          payload: { rowVersion: row.rowVersion, reason },
          mode: 'RunNow',
          silent: true,
        });
      } else {
        response = await certificationExecutionsApi.executeCampaign(row.id, reason);
      }

      if (!isMountedRef.current) return;

      const queueItem = queueItemFromResponse(response);
      if (!queueItem && response.governedTask) {
        if (automaticOpenCampaignIdRef.current === campaignKey) automaticOpenCampaignIdRef.current = null;
        notifySuccess(response.message, 6_000, toastId);
        await mutations.reconcileExecutionLaunch();
        return;
      }
      if (!queueItem) {
        throw new Error('El backend aceptó la solicitud, pero no devolvió el identificador del trabajo en cola.');
      }
      acceptedByWorker = true;

      const initialFeedback = executionLaunchFeedback(row.id, queueItem);
      setActiveExecutionLaunch(row, {
        ...initialFeedback,
        label: 'En cola',
        showTransientStatus: true,
      });
      if (!initialFeedback.failed && automaticOpenCampaignIdRef.current === campaignKey) {
        notifyLoading(
          `${initialFeedback.toastMessage} — “${row.name}”`,
          190_000,
          toastId,
          automaticOpenAction(row, toastId)
        );
      }

      controller = new AbortController();
      runStartTrackingRef.current.set(campaignKey, controller);
      const trackingResult = await waitForCertificationRun(row.id, startedAfter, {
        queueItemId: queueItem.id,
        initialQueueItem: queueItem,
        subscribe: subscribeToExecutionQueue,
        realtimeConnected: executionQueueConnected,
        runAvailabilitySignal,
        signal: controller.signal,
        onQueueItem: (currentQueueItem) => {
          if (!isMountedRef.current) return;
          const feedback = executionLaunchFeedback(row.id, currentQueueItem);
          setActiveExecutionLaunch(row, {
            ...feedback,
            label: 'En cola',
            showTransientStatus: true,
          });
          if (!feedback.failed && automaticOpenCampaignIdRef.current === campaignKey) {
            notifyLoading(
              `${feedback.toastMessage} — “${row.name}”`,
              190_000,
              toastId,
              automaticOpenAction(row, toastId)
            );
          }
        },
      });
      if (!isMountedRef.current) return;
      if (runStartTrackingRef.current.get(campaignKey) === controller) {
        runStartTrackingRef.current.delete(campaignKey);
      }

      if (trackingResult.status === 'failed') {
        if (automaticOpenCampaignIdRef.current === campaignKey) {
          automaticOpenCampaignIdRef.current = null;
        }
        await mutations.reconcileExecutionLaunch();
        if (!isMountedRef.current) return;
        notifyError(
          trackingResult.message,
          `No se pudo iniciar — “${row.name}”`,
          8_000,
          toastId,
          { presentation: 'toast' }
        );
        return;
      }
      if (trackingResult.status === 'timeout') {
        if (automaticOpenCampaignIdRef.current === campaignKey) {
          automaticOpenCampaignIdRef.current = null;
        }
        await mutations.reconcileExecutionLaunch();
        if (!isMountedRef.current) return;
        notifyWarning(
          `Continúa sin apertura automática — “${row.name}”`,
          'El trabajo puede continuar en el worker. Revisalo en Monitor de procesos o Campañas ejecutadas.',
          10_000,
          toastId
        );
        return;
      }

      preserveLaunchUntilActiveRun = true;

      const shouldOpenAutomatically = automaticOpenCampaignIdRef.current === campaignKey;
      if (shouldOpenAutomatically) {
        setActiveExecutionLaunch(row, {
          campaignId: row.id,
          label: 'Abriendo ejecución',
          showTransientStatus: true,
        });
      }

      const runId = String(trackingResult.runId);
      const openExecution = () => navigateEntity({
        strategy: 'state',
        pathname: '/certification-campaigns',
        preserveCurrentSearch: false,
        selection: [['runId', runId]],
      });

      if (automaticOpenCampaignIdRef.current === campaignKey) {
        automaticOpenCampaignIdRef.current = null;
        notifySuccess(`Disponible. Abriendo… — “${row.name}”`, 2_500, toastId);
        openExecution();
        // Conserva la presentación transitoria hasta que la consulta autoritativa
        // incorpore el queueItem activo. Así no cae brevemente al 100% histórico
        // de la campaña antes de mostrar el progreso real de la nueva ejecución.
        await mutations.reconcileExecutionLaunch();
      } else {
        await mutations.reconcileExecutionLaunch();
        if (!isMountedRef.current) return;
        setActiveExecutionLaunch(row, { campaignId: row.id, label: 'Disponible' });
        notifySuccess(
          `Disponible — “${row.name}”`,
          10_000,
          toastId,
          { label: 'Abrir ejecución', onClick: openExecution }
        );
      }
    } catch (cause) {
      if (!isMountedRef.current || (cause instanceof DOMException && cause.name === 'AbortError')) return;
      if (automaticOpenCampaignIdRef.current === campaignKey) {
        automaticOpenCampaignIdRef.current = null;
      }
      dismissNotification(toastId);
      executionLaunchToastIdsRef.current.delete(toastId);
      notifyError(cause, acceptedByWorker
        ? `No se pudo continuar el seguimiento — “${row.name}”`
        : `No se pudo iniciar — “${row.name}”`, 10_000, `${toastId}-error`, {
        presentation: 'toast',
      });
      if (acceptedByWorker || (cause instanceof ApiError && cause.status === 409)) {
        await mutations.reconcileExecutionLaunch();
      }
    } finally {
      if (controller && runStartTrackingRef.current.get(campaignKey) === controller) {
        runStartTrackingRef.current.delete(campaignKey);
      }
      campaignRunningSignalsRef.current.delete(campaignKey);
      // Mientras el run real todavía no figure en la consulta conservamos el
      // lanzamiento en 0%. Si lo quitáramos aquí, la fila reutilizaría por un
      // instante el 100% histórico de la ejecución anterior.
      const currentCampaign = campaignsQuery.allCampaigns.find(campaign => String(campaign.id) === campaignKey);
      const hasRealActiveRun = hasStartedLiveCertificationExecution(currentCampaign);
      if (!preserveLaunchUntilActiveRun || hasRealActiveRun) {
        clearActiveExecutionLaunch(row.id);
      }
    }
  };

  const handleScheduleConfirm = async (row: CampaignRow, startAt: string, reason: string) => {
    await scheduleMutations.scheduleMutation.mutateAsync({
      campaignId: row.id,
      request: {
        startAt,
        reason,
        rowVersion: row.rowVersion,
      },
    });
  };

  const handleReprogramConfirm = async (row: CampaignRow, startAt: string, reason: string) => {
    await scheduleMutations.reprogramMutation.mutateAsync({
      campaignId: row.id,
      request: {
        startAt,
        reason,
        rowVersion: row.rowVersion,
      },
    });
  };

  const handleActivateRecurrence = async (row: CampaignRow) => {
    if (hasActiveGovernedEntityWork(row) || row.canManage === false) return;
    const policies = [scheduleReasonPolicy, createReasonPolicy];
    if (policies.some(policy => !policy.isReady || !policy.operationReasonMode)) return;
    const reason = await confirmOperationReason('edit', {
      mode: policies.some(policy => policy.operationReasonMode === 'Required') ? 'Required'
        : policies.some(policy => policy.operationReasonMode === 'Optional') ? 'Optional' : 'Hidden',
      requiredByApproval: policies.some(policy => policy.operationReasonRequiredByApproval === true),
    }, '', () => { }, {
      title: 'Activar recurrencia', message: `¿Activar la recurrencia de ${row.name}?`, confirmLabel: 'Activar',
    });
    if (reason === null) return;
    try {
      await notifyPromise((async () => {
        return scheduleMutations.activateRecurrenceMutation.mutateAsync({
          campaignId: row.id,
          silent: true,
          settings: {
            recurrenceFrequency: row.recurrenceFrequency || undefined,
            recurrenceWeekDay: row.recurrenceWeekDay || undefined,
            recurrenceDayMode: row.recurrenceDayMode || undefined,
            recurrenceDayOfMonth: row.recurrenceDayOfMonth || undefined,
            recurrenceWeekOrdinal: row.recurrenceWeekOrdinal || undefined,
            recurrenceMonthInterval: row.recurrenceMonthInterval || 1,
            recurrenceMonth: row.recurrenceMonth || undefined,
            recurrenceStartLocal: row.recurrenceStartLocal || undefined,
            recurrenceEndLocalDate: row.recurrenceEndLocalDate || undefined,
            recurrenceMaxOccurrences: row.recurrenceMaxOccurrences || undefined,
            rowVersion: row.rowVersion,
            reason,
          },
        });
      })(), {
        loading: `Activando recurrencia de "${row.name}"...`,
        success: result => result.message || 'Recurrencia activada correctamente.',
        errorMessage: 'No se pudo activar la recurrencia',
      });
    } catch {
      // La notificación ya informa errores de lectura o de activación.
    }
  };

  const handleReprogramRecurrenceConfirm = async (
    row: CampaignRow,
    request: ReprogramRecurrenceRequest
  ) => {
    await scheduleMutations.reprogramRecurrenceMutation.mutateAsync({
      campaignId: row.id,
      request: {
        ...request,
        rowVersion: row.rowVersion,
      },
    });
  };

  const handlePromptConfirm = async (reason: string) => {
    if (!promptTarget) return;
    const { campaign, action } = promptTarget;
    const rowVersion = campaign.rowVersion;

    if (action === 'pauseExecution' || action === 'resumeExecution' || action === 'cancelExecution') {
      if (!campaign.activeRunId) throw new Error('La campaña ya no tiene una ejecución activa. Actualizá la lista.');
      await runControlMutation.mutateAsync({
        runId: campaign.activeRunId,
        action: action === 'pauseExecution' ? 'pause' : action === 'resumeExecution' ? 'resume' : 'cancel',
        request: { reason, rowVersion },
      });
      return;
    }

    if (action === 'cancelSchedule') {
      await scheduleMutations.cancelScheduleMutation.mutateAsync({
        campaignId: campaign.id,
        request: { reason, rowVersion },
      });
    } else {
      const controlAction =
        action === 'pauseRecurrence'
          ? 'pause'
          : action === 'resumeRecurrence'
            ? 'resume'
            : 'cancel';
      await scheduleMutations.controlRecurrenceMutation.mutateAsync({
        campaignId: campaign.id,
        request: { action: controlAction, reason, rowVersion },
      });
    }
  };

  const columns = useMemo(
    () =>
      getCampaignColumns({
        canEdit,
        canRunDraft,
        canRunAgain: canReadRuns && canRunAgain,
        onEdit: (row) => {
          setFormMode('edit');
          navigateEntity({
            strategy: 'state',
            selection: [['campaignId', row.id], ['mode', 'edit']],
            detailHistory: {
              scope: CAMPAIGN_DETAIL_HISTORY_SCOPE,
              open: true,
              currentOpen: hasOpenCampaignDetail,
            },
          });
        },
        onClone: canCreate ? (row) => {
          setFormMode('clone');
          navigateEntity({
            strategy: 'state',
            selection: [['campaignId', row.id], ['mode', 'clone']],
            detailHistory: {
              scope: CAMPAIGN_DETAIL_HISTORY_SCOPE,
              open: true,
              currentOpen: hasOpenCampaignDetail,
            },
          });
        } : undefined,
        onExecute: handleExecute,
        runReasonPolicyReady: runReasonPolicy.isReady && Boolean(runReasonPolicy.operationReasonMode),
        createReasonPolicyReady: createReasonPolicy.isReady && Boolean(createReasonPolicy.operationReasonMode),
        deleteReasonPolicyReady: deleteReasonPolicy.isReady && Boolean(deleteReasonPolicy.operationReasonMode),
        scheduleReasonPolicyReady: scheduleReasonPolicy.isReady && Boolean(scheduleReasonPolicy.operationReasonMode),
        onDelete: canDelete ? handleDelete : undefined,
        onViewCertifications: canReadRuns ? (row) => {
          navigateToCampaignExecutions(row);
        } : undefined,
        onSchedule: canSchedule ? ((row) => setScheduleTarget(row)) : undefined,
        onReprogram: canSchedule ? ((row) => setReprogramTarget(row)) : undefined,
        onPauseExecution: canReadRuns && canPauseRun ? (row => setPromptTarget({
          campaign: row, action: 'pauseExecution', maxLength: 4000,
          title: 'Pausar ejecución', confirmLabel: 'Pausar', placeholder: 'Ingresá el motivo de la pausa...'
        })) : undefined,
        onResumeExecution: canReadRuns && canResumeRun ? (row => setPromptTarget({
          campaign: row, action: 'resumeExecution', maxLength: 4000,
          title: 'Reanudar ejecución', confirmLabel: 'Reanudar', placeholder: 'Ingresá el motivo para continuar...'
        })) : undefined,
        onCancelExecution: canReadRuns && canCancelRun ? (row => setPromptTarget({
          campaign: row, action: 'cancelExecution', maxLength: 4000,
          title: 'Cancelar ejecución', confirmLabel: 'Cancelar ejecución', placeholder: 'Ingresá el motivo de la cancelación...'
        })) : undefined,
        onCancelSchedule: canCancelSchedule ? ((row) =>
          setPromptTarget({
            campaign: row,
            action: 'cancelSchedule',
            title: 'Cancelar programación',
            confirmLabel: 'Cancelar programación',
            placeholder: 'Ingresá el motivo de la cancelación...',
          })) : undefined,
        onActivateRecurrence: canSchedule ? ((row) => void handleActivateRecurrence(row)) : undefined,
        onReprogramRecurrence: canSchedule ? ((row) => setReprogramRecurrenceTarget(row)) : undefined,
        onPauseRecurrence: canPauseSchedule ? ((row) =>
          setPromptTarget({
            campaign: row,
            action: 'pauseRecurrence',
            title: 'Pausar recurrencia',
            confirmLabel: 'Pausar recurrencia',
            placeholder: 'Ingresá el motivo obligatorio de la pausa...',
          })) : undefined,
        onResumeRecurrence: canResumeSchedule ? ((row) =>
          setPromptTarget({
            campaign: row,
            action: 'resumeRecurrence',
            title: 'Reanudar recurrencia',
            confirmLabel: 'Reanudar recurrencia',
            placeholder: 'Ingresá el motivo obligatorio de la reanudación...',
          })) : undefined,
        onCancelRecurrence: canCancelSchedule ? ((row) =>
          setPromptTarget({
            campaign: row,
            action: 'cancelRecurrence',
            title: 'Cancelar recurrencia',
            confirmLabel: 'Cancelar recurrencia',
            placeholder: 'Ingresá el motivo obligatorio de la cancelación...',
          })) : undefined,
        timeZoneIanaId,
        sort: campaignsQuery.sort,
        onSort: field => {
          if (field === 'nextExecutionAt') setGroupingMode('none');
          campaignsQuery.changeSort(field);
        },
        executionLaunches,
      }),
    [
      modalManager,
      campaignNavigation.mode,
      hasOpenCampaignDetail,
      campaignsQuery.sort,
      campaignsQuery.changeSort,
      navigateEntity,
      timeZoneIanaId,
      executionLaunches,
      requestManualReason,
      canCreate, canEdit, canDelete, canSchedule, canCancelSchedule, canPauseSchedule, canResumeSchedule, canRunDraft, canReadRuns, canRunAgain, canPauseRun, canResumeRun, canCancelRun,
      runReasonPolicy.isReady,
      runReasonPolicy.operationReasonMode,
      createReasonPolicy.isReady,
      createReasonPolicy.operationReasonMode,
      deleteReasonPolicy.isReady,
      deleteReasonPolicy.operationReasonMode,
      scheduleReasonPolicy.isReady,
      scheduleReasonPolicy.operationReasonMode,
      executionQueueConnected,
      subscribeToExecutionQueue,
    ]
  );

  const rowGrouping = useMemo<DataTableRowGrouping<CampaignRow> | undefined>(() => {
    switch (groupingMode) {
      case 'mode':
        return {
          getRowType: resolveCampaignExecutionMode,
          groups: CAMPAIGN_EXECUTION_MODE_GROUPS,
        };
      case 'status':
        return {
          getRowType: (row: CampaignRow) => resolveCampaignStatusGroup(
            row,
            Boolean(executionLaunches[String(row.id)]?.showTransientStatus),
          ),
          groups: CAMPAIGN_STATUS_GROUPS,
        };
      case 'none':
        return undefined;
    }
  }, [groupingMode, executionLaunches]);

  useEffect(() => {
    if (!modalManager.selectedId || !modalManager.isOpen || campaignsQuery.loading) return;
    const current = campaignsQuery.allCampaigns.find((c) => c.id === modalManager.selectedId);
    if (!current) {
      void modalManager.closeModal(true);
      return;
    }
    if (current !== modalManager.selectedItem) modalManager.setSelectedItem(current);
  }, [
    campaignsQuery.allCampaigns,
    campaignsQuery.loading,
    modalManager.selectedId,
    modalManager.isOpen,
    modalManager.selectedItem,
    modalManager,
  ]);

  return (
    <PageContainer>
      <SplitLayout<CampaignRow>
        layoutMode="fullscreen"
        manager={modalManager}
        pageHeader={
          <>
          <PageHeader
            title="Procesos de certificación"
            description="Definiciones de campaña dentro de tu alcance. Consultá el historial de resultados en Campañas ejecutadas."
            icon={
              <UserCardIconBadge
                icon={<PlayCircle size={20} />}
                textColor="text-[#5088f6] h-[32px] w-[32px] p-[1px]"
                bgColor="bg-[#e4eafd]"
              />
            }
          />
          {campaignsQuery.isError && <p role="alert" className="text-sm text-destructive">
            {campaignsQuery.error?.message ?? 'No se pudo consultar la lista de campañas.'}
          </p>}
          </>
        }
        breadcrumbActionsSlot={
          <CatalogReportExportAction
            reportCode="LIST_CERTIFICATION_CAMPAIGNS"
            title="Listado de Procesos de certificación"
            columns={certificationCampaignListColumns}
            total={campaignsQuery.total}
            loading={campaignsQuery.loading}
            filters={{
              search: campaignsQuery.search.trim(),
              status: campaignsQuery.statusFilter === 'all' ? '' : campaignsQuery.statusFilter,
              sortBy: campaignsQuery.sort?.field ?? 'name',
              sortDir: campaignsQuery.sort?.direction ?? 'asc',
            }}
          />
        }
        rows={campaignsQuery.items}
        loading={campaignsQuery.loading}
        columns={columns}
        getRowId={(row: CampaignRow) => row.id}
        rowGrouping={rowGrouping}
        total={campaignsQuery.total}
        page={campaignsQuery.page}
        pageSize={campaignsQuery.pageSize}
        onPageChange={campaignsQuery.onPageChange}
        createAction={canCreate ? {
          label: 'Crear',
          tooltip: 'Crear campaña de certificación',
        } : undefined}
        onRowClick={() => {
          setFormMode('edit');
        }}
        onSelect={(row) => {
          if (row) {
            if (
              String(campaignNavigation.id ?? '') !== String(row.id)
              || campaignNavigation.mode !== 'edit'
            ) {
              navigateEntity({
                strategy: 'state',
                selection: [['campaignId', row.id], ['mode', 'edit']],
                detailHistory: {
                  scope: CAMPAIGN_DETAIL_HISTORY_SCOPE,
                  open: true,
                  currentOpen: hasOpenCampaignDetail,
                },
              });
            }
            return;
          }
          if (campaignNavigation.source !== null) {
            navigateEntity({
              strategy: 'state',
              selection: [['campaignId', null], ['mode', null]],
              detailHistory: {
                scope: CAMPAIGN_DETAIL_HISTORY_SCOPE,
                open: false,
                currentOpen: true,
              },
            });
          }
        }}
        searchSlot={
          <SearchInput
            value={campaignsQuery.search}
            onSearchChange={campaignsQuery.setSearch}
            placeholder="Buscar campañas..."
          />
        }
        filterSlot={
          <PillGroup
            maxVisible={3}
            groups={{
              id: 'status',
              options: CERTIFICATION_CAMPAIGN_STATUS_FILTER_OPTIONS,
              value: campaignsQuery.statusFilter,
              onChange: campaignsQuery.setStatusFilter,
            }}
          />
        }
        actionsSlot={
          <div className="flex items-center gap-1.5">
            <DataTableGroupingControl
              value={groupingMode}
              options={CAMPAIGN_GROUPING_OPTIONS}
              onChange={setGroupingMode}
            />
            <RefreshButton
              onRefresh={campaignsQuery.refresh}
              loading={campaignsQuery.loading}
            />
          </div>
        }
        createTitle={
          previewState.isOpen
            ? `${previewState.formState?.campaignName || 'Campaña'} / Vista previa`
            : 'Nueva campaña de certificación'
        }
        editTitle={
          previewState.isOpen
            ? `${previewState.formState?.campaignName || 'Campaña'} / Vista previa`
            : formMode === 'clone'
              ? 'Nueva campaña de certificación'
              : modalManager.selectedItem
                ? modalManager.selectedItem.name
                : 'Campaña'
        }
        createSlot={
          <div className="flex flex-col flex-1 h-full min-h-0">
            {previewState.isOpen && (
              <DetailActions>
                <UiTooltip text="Volver a la edición" side="bottom" align="center">
                  <SplitHeaderButton
                    onClick={() => setPreviewState((prev) => ({ ...prev, isOpen: false }))}
                    aria-label="Volver a la edición"
                  >
                    <ArrowLeft size={16} />
                  </SplitHeaderButton>
                </UiTooltip>
              </DetailActions>
            )}
            <div
              className={cn(
                'flex flex-col flex-1 h-full min-h-0',
                previewState.isOpen && 'hidden'
              )}
            >
              <CertificationProcessForm
                initialData={null}
                mode="edit"
                onNavigatePreview={(preview, form, onLaunch) => {
                  setPreviewState({ isOpen: true, data: preview, formState: form, onLaunch });
                }}
                onComplete={handleFormComplete}
              />
            </div>
            {previewState.isOpen && previewState.data && previewState.formState && (
              <div className="flex flex-col flex-1 h-full min-h-0 overflow-y-auto sataxis-custom-scrollbar">
                <CertificationProcessPreviewView
                  campaignName={previewState.formState.campaignName || 'Campaña de certificación'}
                  scopeSummary={`${previewState.formState.campaignName} · Origen y alcance multidimensional resuelto`}
                  includeAllOrg={previewState.formState.organizationalAll}
                  previewData={previewState.data}
                  formState={previewState.formState}
                  onLaunch={previewState.onLaunch ? handleLaunchFromPreview : undefined}
                  onBack={() => setPreviewState((prev) => ({ ...prev, isOpen: false }))}
                  isLaunching={isLaunching}
                />
              </div>
            )}
          </div>
        }
        editSlot={(item: CampaignRow | null) => (
          <div className="flex flex-col flex-1 h-full min-h-0">
            {previewState.isOpen && (
              <DetailActions>
                <UiTooltip text="Volver a la edición" side="bottom" align="center">
                  <SplitHeaderButton
                    onClick={() => setPreviewState((prev) => ({ ...prev, isOpen: false }))}
                    aria-label="Volver a la edición"
                  >
                    <ArrowLeft size={16} />
                  </SplitHeaderButton>
                </UiTooltip>
              </DetailActions>
            )}
            <div
              className={cn(
                'flex flex-col flex-1 h-full min-h-0',
                previewState.isOpen && 'hidden'
              )}
            >
              <CertificationProcessForm
                key={`${(item || modalManager.selectedItem)?.id ?? 'edit'}:${formMode}`}
                initialData={item || modalManager.selectedItem}
                mode={formMode}
                onNavigatePreview={(preview, form, onLaunch) => {
                  setPreviewState({ isOpen: true, data: preview, formState: form, onLaunch });
                }}
                onComplete={handleFormComplete}
              />
            </div>
            {previewState.isOpen && previewState.data && previewState.formState && (
              <div className="flex flex-col flex-1 h-full min-h-0 overflow-y-auto sataxis-custom-scrollbar">
                <CertificationProcessPreviewView
                  campaignName={previewState.formState.campaignName || 'Campaña de certificación'}
                  scopeSummary={`${previewState.formState.campaignName} · Origen y alcance multidimensional resuelto`}
                  includeAllOrg={previewState.formState.organizationalAll}
                  previewData={previewState.data}
                  formState={previewState.formState}
                  onLaunch={previewState.onLaunch ? handleLaunchFromPreview : undefined}
                  onBack={() => setPreviewState((prev) => ({ ...prev, isOpen: false }))}
                  isLaunching={isLaunching}
                />
              </div>
            )}
          </div>
        )}
      />

      {/* Diálogos de programación y recurrencia */}
      <ScheduleCampaignDialog
        open={Boolean(scheduleTarget)}
        campaign={scheduleTarget}
        onClose={() => setScheduleTarget(null)}
        onConfirm={handleScheduleConfirm}
        isProcessing={scheduleMutations.isProcessing}
      />

      <ReprogramCampaignDialog
        open={Boolean(reprogramTarget)}
        campaign={reprogramTarget}
        onClose={() => setReprogramTarget(null)}
        onConfirm={handleReprogramConfirm}
        isProcessing={scheduleMutations.isProcessing}
      />

      <ReprogramRecurrenceDialog
        open={Boolean(reprogramRecurrenceTarget)}
        campaign={reprogramRecurrenceTarget}
        onClose={() => setReprogramRecurrenceTarget(null)}
        onConfirm={handleReprogramRecurrenceConfirm}
        isProcessing={scheduleMutations.isProcessing}
      />

      {promptTarget && (
        <PromptReasonDialog
          open={Boolean(promptTarget)}
          title={promptTarget.title}
          subtitle={`Campaña: ${promptTarget.campaign.name}`}
          confirmLabel={promptTarget.confirmLabel}
          placeholder={promptTarget.placeholder}
          maxLength={promptTarget.maxLength}
          reasonMode={promptTarget.action.endsWith('Execution') ? 'Required'
            : promptTarget.action === 'pauseRecurrence' ? pauseScheduleReasonPolicy.operationReasonMode ?? 'Required'
              : promptTarget.action === 'resumeRecurrence' ? resumeScheduleReasonPolicy.operationReasonMode ?? 'Required'
                : cancelScheduleReasonPolicy.operationReasonMode ?? 'Required'}
          policyReady={promptTarget.action.endsWith('Execution') || (promptTarget.action === 'pauseRecurrence'
            ? pauseScheduleReasonPolicy.isReady : promptTarget.action === 'resumeRecurrence'
              ? resumeScheduleReasonPolicy.isReady : cancelScheduleReasonPolicy.isReady)}
          onClose={() => setPromptTarget(null)}
          onConfirm={handlePromptConfirm}
          isProcessing={scheduleMutations.isProcessing || runControlMutation.isPending}
        />
      )}
    </PageContainer>
  );
}
