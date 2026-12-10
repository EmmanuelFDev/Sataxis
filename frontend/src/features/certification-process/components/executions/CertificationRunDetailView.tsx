import { CertificationRunOverviewIndicators } from '@/features/campaigns/components/CertificationRunOverviewIndicators';
import { CertificationTableMessage } from '@/features/campaigns/components/CertificationTableMessage';
import { OperationalAlerts } from '@/shared/ui/OperationalAlerts';
import { TooltipIconButton } from '@/components/TooltipIconButton';
import { Button } from '@/components/ui/button';
import { useAuth, useResourcePermission } from '@/features/auth/AuthContext';
import { EvidencePackageSummary, EvidenceSourcesPanel } from '@/features/campaigns/components/CampaignRunSummary';
import { AccountDiscoveryRunPanel } from '@/features/account-discovery/AccountDiscoveryRunPanel';
import { useAccountDiscoveryPermissions } from '@/features/account-discovery/useAccountDiscoveryPermissions';
import { UnclassifiedExternalAccessesPanel } from '@/features/campaigns/components/UnclassifiedExternalAccessesPanel';
import type { CertificationHierarchyLoadingPolicy } from '@/features/campaigns/domain/certificationHierarchyLoadingPolicy';
import type { CertificationPersonResult } from '@/features/campaigns/domain/campaignTypes';
import {
  CertificationPersonAccessDrawer,
  type CertificationPersonAccessDrawerTab,
} from '@/features/campaigns/components/CertificationPersonAccessDrawer';
import { useCertificationPersonDetail } from '@/features/campaigns/hooks/useCertificationPersonDetail';
import { useCertificationHierarchyEngine } from '@/features/campaigns/hooks/useCertificationHierarchyEngine';
import type { EntityId } from '@/shared/entityId';
import { useEntityNavigation } from '@/shared/hooks/useEntityNavigation';
import { useUnsavedChangesGuard } from '@/shared/hooks/useUnsavedChangesGuard';
import { useUnsavedChangesScope } from '@/shared/hooks/useUnsavedChangesScope';
import { UnsavedChangesNavigationContext } from '@/shared/hooks/UnsavedChangesNavigationContext';
import { SplitLayoutContext } from '@/shared/ui/SplitLayout/SplitLayoutContext';
import { KpiStatCard } from '@/shared/ui/Dashboard/KpiStatCard';
import { getTickGaugeTheme, TickGaugeCard } from '@/shared/ui/Dashboard/TickGaugeCard';
import { DateCell } from '@/shared/ui/DateCell/DateCell';
import { PageContainer } from '@/shared/ui/PageContainer/PageContainer';
import { PageHeader } from '@/shared/ui/PageHeader/PageHeader';
import { OperationalProgressCell } from '@/shared/ui/OperationalProgressCell/OperationalProgressCell';
import { certificationProgressPresentation } from '../../domain/certificationExecutionProgress';
import { DetailActions } from '@/shared/ui/SplitLayout/SplitHeaderButton';
import { Tab, Tabs } from '@/shared/ui/Tabs/Tabs';
import {
  BarChart3,
  CheckCircle2,
  CircleDot,
  Database,
  LayoutGrid,
  KeyRound,
  List,
  ListTodo,
  Loader2,
  RotateCcw,
  ShieldAlert,
  TriangleAlert,
  Users,
} from 'lucide-react';
import { useCallback, useContext, useEffect, useRef, useState } from 'react';
import { useCertificationRunMutations } from '../../hooks/useCertificationRunMutations';
import { useCertificationRunHeaderQuery } from '../../hooks/useCertificationRunHeaderQuery';
import type {
  CertificationCampaignRunLiveProgressDto,
  CertificationCampaignRunHeaderDto,
} from '../../domain/certificationExecution.types';
import { PromptReasonDialog } from '../scheduling/CampaignRecurrenceActions';
import { useGeneralOperationReasonMode } from '@/features/access-approval-policy/hooks/useGeneralOperationReasonMode';
import { confirmOperationReason } from '@/shared/governed-operations/confirmOperationReason';
import { CertificationHierarchyTab } from './tabs/CertificationHierarchyTab';
import { CertificationNominalResultsTab } from './tabs/CertificationNominalResultsTab';
import { CertificationTimelineTab } from './tabs/CertificationTimelineTab';
import { CertificationPdfExportAction } from './CertificationPdfExportAction';
import { CertificationRemediationBatchAction } from './CertificationRemediationBatchAction';
import { CertificationRunIncidentsTab } from './tabs/CertificationRunIncidentsTab';
import { CertificationRunItemQuery } from './tabs/CertificationRunItemQuery';
import { CertificationRunSummaryQuery } from './tabs/CertificationRunSummaryQuery';
import { CertificationRunFindingsQuery } from './tabs/CertificationRunFindingsQuery';
import {
  useCertificationRunGuidedTour,
  type CertificationRunTourTab,
} from '../../hooks/useCertificationRunGuidedTour';

export interface CertificationRunDetailViewProps {
  runId: EntityId;
  ianaTimeZone?: string;
  onClose?: () => void;
  initialTab?: 'summary' | 'findings' | 'incidents' | 'item';
  initialItemId?: string;
  /** Permite desactivar el tutorial de primera visita sin retirar su implementación. */
  enableFirstVisitTour?: boolean;
}

type CertificationRunDetailTab =
  | 'item'
  | CertificationRunTourTab;

type SuccessfulRunAction = 'verified' | 'retried' | null;

const HIERARCHY_LOADING_POLICY = {
  mode: 'viewport',
  /* pageSize: 10, */
  /* paginationDepth: 1, */
  maxAutoExpandDepth: 2,
  observerSettleMs: 20,
} satisfies CertificationHierarchyLoadingPolicy;

export function CertificationRunDetailView({
  runId,
  ianaTimeZone = 'UTC',
  initialTab = 'summary',
  initialItemId,
  enableFirstVisitTour = true,
}: CertificationRunDetailViewProps) {
  const draftScope = useUnsavedChangesScope();
  const layout = useContext(SplitLayoutContext);
  useEffect(() => {
    // Este contenedor de consulta reúne sus formularios hijos; los comentarios
    // no sustituyen el guard del contenedor ni el de un modal anidado.
    layout?.registerBeforeClose(draftScope.confirmDeparture);
    return () => layout?.registerBeforeClose(null);
  }, [layout?.registerBeforeClose, draftScope.confirmDeparture]);
  const {
    header: detail,
    progress,
    refetch,
    loading,
    isTerminal,
    error,
  } = useCertificationRunHeaderQuery(runId);

  if (loading && !detail) {
    return <CertificationRunLoadingState progress={progress} terminal={isTerminal} />;
  }

  if (!detail) {
    return (
      <div className="flex flex-col items-center justify-center p-8 gap-3 border border-soft rounded-xl bg-white dark:bg-zinc-900">
        <span className="text-sm text-rose-600">
          {error?.message || 'No se pudo cargar el detalle de la ejecución.'}
        </span>
        <Button type="button" variant="outline" size="sm" onClick={() => void refetch()}>
          Reintentar
        </Button>
      </div>
    );
  }

  return (
    <UnsavedChangesNavigationContext.Provider value={draftScope.navigation}>
    <CertificationRunDetailLoadedView
      runId={runId}
      key={String(runId)}
      ianaTimeZone={ianaTimeZone}
      detail={detail}
      refreshError={error?.message}
      onRefresh={() => void refetch()}
      initialTab={initialTab}
      initialItemId={initialItemId}
      enableFirstVisitTour={enableFirstVisitTour}
    />
    </UnsavedChangesNavigationContext.Provider>
  );
}

function CertificationRunDetailLoadedView({
  runId,
  ianaTimeZone,
  detail,
  refreshError,
  onRefresh,
  initialTab = 'summary',
  initialItemId,
  enableFirstVisitTour,
}: {
  runId: EntityId;
  ianaTimeZone: string;
  detail: CertificationCampaignRunHeaderDto;
  refreshError?: string;
  onRefresh: () => void;
  initialTab?: 'summary' | 'findings' | 'incidents' | 'item';
  initialItemId?: string;
  enableFirstVisitTour: boolean;
}) {
  const navigateEntity = useEntityNavigation();
  const { currentSysUser } = useAuth();
  const canVerify = useResourcePermission('CertificationCampaignRun.Verify');
  const canRetry = useResourcePermission('CertificationCampaignRun.RetryFailedSources');
  const canRemediate = useResourcePermission('CertificationCampaignRun.Remediate');
  const canReadDeviations = useResourcePermission('AccessDeviation.Read');
  const canReadWorker = useResourcePermission('Worker.Read');
  const { canRead: canReadDiscovery } = useAccountDiscoveryPermissions();
  const mutations = useCertificationRunMutations();
  const generalReasonMode = useGeneralOperationReasonMode(canRetry);
  const [verifyDialogOpen, setVerifyDialogOpen] = useState(false);
  const [verificationVersion, setVerificationVersion] = useState(detail.run.rowVersion);
  const [activeTab, setActiveTab] = useState<CertificationRunDetailTab>(initialTab);
  const activeTabRef = useRef(activeTab);
  activeTabRef.current = activeTab;
  const navigation = useContext(UnsavedChangesNavigationContext);
  const changeTab = useCallback(async (next: CertificationRunDetailTab) => {
    if (next === activeTabRef.current) return;
    if (navigation?.confirmDeparture && !await navigation.confirmDeparture()) return;
    setActiveTab(next);
  }, [navigation]);
  const personDetail = useCertificationPersonDetail(String(runId));
  const [personDrawerInitialTab, setPersonDrawerInitialTab] = useState<CertificationPersonAccessDrawerTab>('resumen');
  const openPersonDrawer = useCallback((person: CertificationPersonResult, initialTab: CertificationPersonAccessDrawerTab) => {
    setPersonDrawerInitialTab(initialTab);
    void personDetail.loadDetail(person);
  }, [personDetail.loadDetail]);
  const openPersonResult = useCallback((person: CertificationPersonResult) => {
    openPersonDrawer(person, 'findings');
    void changeTab('nominal-results');
  }, [changeTab, openPersonDrawer]);
  const [successfulAction, setSuccessfulAction] = useState<SuccessfulRunAction>(null);
  const [retryQueueItemId, setRetryQueueItemId] = useState<EntityId | null>(null);
  const [retryReason, setRetryReason] = useState('');
  const tourRootRef = useRef<HTMLDivElement | null>(null);
  useUnsavedChangesGuard(retryReason !== '' && successfulAction !== 'retried',
    mutations.retryFailedSourcesMutation.isPending, {
    blockSearchChanges: true, blockStateChanges: true, registerBeforeClose: false,
    preventExitWhileSaving: true,
  });
  const run = detail.run;
  const hasFindings = run.deviationCount > 0 || Object.values(detail.findingSeverities).some(count => count > 0);

  useCertificationRunGuidedTour({
    enabled: enableFirstVisitTour,
    ready: Boolean(detail.overview) && !verifyDialogOpen && retryReason === '',
    storageKey: currentSysUser
      ? `sataxis:tour:certification-run:v2:${String(currentSysUser.id)}`
      : undefined,
    rootElementRef: tourRootRef,
    activeTab,
    setActiveTab: changeTab,
  });

  useEffect(() => {
    setActiveTab(initialTab);
    setSuccessfulAction(null);
    setRetryQueueItemId(null);
    setRetryReason('');
    setVerifyDialogOpen(false);
  }, [runId, initialTab, initialItemId]);
  const constrainedTab = (activeTab === 'nominal-results'
    || activeTab === 'evidence'
    || activeTab === 'findings'
    || activeTab === 'incidents'
    || activeTab === 'accounts'
    || activeTab === 'external-accesses'
    || activeTab === 'hierarchy');

  const campaignName = run.campaignName || 'Campaña ejecutada';

  const handleVerifyConfirm = async (comment: string) => {
    await mutations.verifyRunMutation.mutateAsync({
      runId,
      comment,
      rowVersion: verificationVersion,
    });
    setSuccessfulAction('verified');
    setVerifyDialogOpen(false);
  };

  const handleRetryFailedSources = async () => {
    if (!generalReasonMode.isReady || !generalReasonMode.mode) return;
    const operationReason = await confirmOperationReason('edit', {
      mode: generalReasonMode.mode,
      requiredByApproval: false,
    }, retryReason, setRetryReason, {
      title: 'Confirmar reintento',
      message: `¿Reintentar las fuentes fallidas de ${campaignName}?`,
      confirmLabel: 'Reintentar',
    });
    if (operationReason === null) return;
    try {
      const response = await mutations.retryFailedSourcesMutation.mutateAsync({ runId, operationReason });
      setRetryQueueItemId(response.queueItem.id);
      setSuccessfulAction('retried');
      setRetryReason('');
    } catch {
      // La mutación ya notifica el error; las acciones deben continuar disponibles.
    }
  };

  const verificationCompleted = Boolean(run.verifiedAt) || successfulAction === 'verified';
  const retryCompleted = successfulAction === 'retried';
  const showVerifyAction = (canVerify && run.canVerify) || verificationCompleted;
  const showRetryAction = canRetry && !run.campaignDeleted
    && (run.unavailableEvidenceSourceCount > 0 || (run.retryableDiscoverySourceCount ?? 0) > 0 || retryCompleted);
  const workItemId = retryQueueItemId ?? run.latestRetryQueueItemId ?? run.executionQueueItemId;
  const showingRetryWork = Boolean(retryQueueItemId ?? run.latestRetryQueueItemId);

  return (
    <PageContainer className='px-0 pt-1'>
      <div ref={tourRootRef} className="contents">
      {refreshError && <CertificationTableMessage role="alert" className="flex items-center justify-between gap-3">
        <span>{refreshError}</span>
        <Button type="button" variant="outline" size="sm" onClick={onRefresh}>Reintentar</Button>
      </CertificationTableMessage>}
      <DetailActions
        key={`${runId}-${campaignName}-${verificationCompleted ? 'verified' : 'verifiable'}-${mutations.verifyRunMutation.isPending ? 'verifying' : 'verify-idle'}-${retryCompleted ? 'retried' : 'retryable'}-${mutations.retryFailedSourcesMutation.isPending ? 'retrying' : 'retry-idle'}`}
      >
        <div className="flex items-center gap-1">
          {canRemediate && !run.campaignDeleted && (run.status === 'PendingVerification' || run.status === 'Verified')
            && <CertificationRemediationBatchAction runId={runId} />}
          {showVerifyAction && (
            <TooltipIconButton
              tooltipText={verificationCompleted ? 'Ejecución verificada' : 'Verificar ejecución'}
              onClick={() => { setVerificationVersion(run.rowVersion); setVerifyDialogOpen(true); }}
              disabled={mutations.verifyRunMutation.isPending || verificationCompleted}
              className="gap-1 !px-2 text-xs font-medium text-secondary-color"
            >
              <CheckCircle2 className="size-3.5 shrink-0" />
              <span className="hidden lg:inline">
                {verificationCompleted ? 'Verificado' : 'Verificar'}
              </span>
            </TooltipIconButton>
          )}

          {showRetryAction && (
            <TooltipIconButton
              tooltipText={retryCompleted ? 'Fuentes reintentadas' : 'Reintentar capturas y descubrimientos fallidos'}
              onClick={() => void handleRetryFailedSources()}
              disabled={mutations.retryFailedSourcesMutation.isPending || retryCompleted || !generalReasonMode.isReady}
              className="gap-1 !px-2 text-xs font-medium text-secondary-color"
            >
              <RotateCcw className="size-3.5 shrink-0" />
              <span className="hidden lg:inline">
                {retryCompleted ? 'Reintentado' : 'Reintentar'}
              </span>
            </TooltipIconButton>
          )}

          {workItemId && canReadWorker && (
            <TooltipIconButton
              tooltipText={showingRetryWork ? 'Ir al trabajo del reintento' : run.status === 'Failed' ? 'Ir al trabajo fallido del Worker' : 'Ir al trabajo del Worker'}
              onClick={() => navigateEntity({
                strategy: 'state',
                pathname: '/worker-operations',
                preserveCurrentSearch: false,
                selection: [['itemId', workItemId], ['mode', 'view']],
              })}
              className="gap-1 !px-2 text-xs font-medium text-secondary-color"
            >
              <ListTodo className="size-3.5 shrink-0" />
              <span className="hidden lg:inline">Ir a trabajo</span>
            </TooltipIconButton>
          )}

          <CertificationPdfExportAction key={runId} runId={runId} available={Boolean(run.finishedAt)} />

          {hasFindings && canReadDeviations && (
            <TooltipIconButton
              tooltipText="Ir a desvíos"
              onClick={() => navigateEntity({
                strategy: 'state',
                pathname: '/accessdeviations',
                preserveCurrentSearch: false,
                selection: [['tab', 'deviations'], ['runId', runId]],
              })}
              className="gap-1 !px-2 text-xs font-medium text-secondary-color"
            >
              <ShieldAlert className="size-3.5 shrink-0" />
              <span className="hidden lg:inline">Ir a Desvíos</span>
            </TooltipIconButton>
          )}
        </div>
      </DetailActions>

      {/* Header Resumen de la Ejecución */}
      <div
        className="flex flex-col md:flex-row md:items-center justify-between gap-4"
        data-certification-tour="context"
      >
        <div className="flex flex-col gap-1">
          <PageHeader
            BorderBottom={false}
            title={campaignName}
          />

          <div className="flex items-center gap-2 px-2 text-sm text-secondary-color">

            <span>
              Iniciado: <DateCell value={run.startedAt} />
            </span>
            {run.finishedAt && (
              <>
                <span>·</span>
                <span>
                  Finalizado: <DateCell value={run.finishedAt} />
                </span>
              </>
            )}
            {run.verifiedAt && (
              <>
                <span>·</span>
                <span className="">
                  Verificado el <DateCell value={run.verifiedAt} />
                </span>
              </>
            )}
          </div>
        </div>
      </div>

      {/*      {run.verificationComment && (
        <div className="p-3.5 rounded-xl border border-soft bg-muted/40 text-xs text-secondary-color">
          <strong className="text-primary-color block mb-1">Comentario de verificación:</strong>
          {run.verificationComment}
        </div>
      )} */}
      <CertificationRunOverviewIndicators overview={detail.overview} incidentCount={run.incidentCount}
        onOpenIncidents={() => { void changeTab('incidents'); }} onOpenFindings={() => { void changeTab('findings'); }} />

      {/* Secciones estructuradas en Pestañas debajo de los KPIs */}
      <Tabs<CertificationRunDetailTab>
        value={activeTab}
        onValueChange={next => { void changeTab(next); }}
        ariaLabel="Secciones del resultado de la certificación"
        className={constrainedTab ? 'w-full flex-1 min-h-0' : 'w-full'}
        contentClassName={activeTab === 'summary' || activeTab === 'accounts' || activeTab === 'external-accesses'
          ? 'flex min-h-0 flex-1 flex-col overflow-y-auto overflow-x-hidden sataxis-custom-scrollbar'
          : constrainedTab ? 'flex min-h-0 flex-1 flex-col overflow-hidden' : ''}
        tabClassName="m-0"
        headerClassName="m-0"
      >
        {initialItemId && <Tab name="item" label="Ítem de Certificación" icon={<List className="w-4 h-4 shrink-0" />}>
          <CertificationRunItemQuery runId={runId} itemId={initialItemId} />
        </Tab>}
        <Tab name="summary" label="Resumen" icon={<BarChart3 className="w-4 h-4 shrink-0" />}>
          <div className="pt-3 flex h-full min-h-0 flex-1 flex-col gap-4">
            <OperationalAlerts
              governedOperations={run.governedOperations ?? []}
              pendingOperations={run.pendingOperations}
            />
            <CertificationRunSummaryQuery
              header={detail}
              ianaTimeZone={ianaTimeZone}
              onOpenIncidents={() => { void changeTab('incidents'); }}
              onOpenPersonResult={openPersonResult}
            />
          </div>
        </Tab>

        {(
          <Tab name="nominal-results" label="Resultados" icon={<CircleDot className="w-4 h-4 shrink-0" />} contentLayout="edge-to-edge">
            <div className="flex h-full min-h-0 flex-1 flex-col">
              <CertificationNominalResultsTab
                runId={runId}
                ianaTimeZone={ianaTimeZone}
                tabPanel
                onPersonOpen={openPersonDrawer}
              />
            </div>
          </Tab>
        )}

        {(
          <Tab name="findings" label={`Desvíos (${run.deviationCount})`} icon={<TriangleAlert className="w-4 h-4 shrink-0" />} contentLayout="edge-to-edge">
            <div className="flex h-full min-h-0 flex-1 flex-col">
              <CertificationRunFindingsQuery
                runId={runId}
                status={run.status}
                overview={detail.overview}
                ianaTimeZone={ianaTimeZone}
                onRefresh={onRefresh}
              />
            </div>
          </Tab>
        )}

        {(
          <Tab name="incidents" label={`Incidencias (${run.incidentCount})`} icon={<TriangleAlert className="w-4 h-4 shrink-0" />} contentLayout="edge-to-edge">
            <div className="flex h-full min-h-0 flex-1 flex-col">
              <CertificationRunIncidentsTab key={String(runId)} runId={runId} onRefresh={onRefresh} />
            </div>
          </Tab>
        )}

        {(
          <Tab name="hierarchy" label="Jerarquía" icon={<LayoutGrid className="w-4 h-4 shrink-0" />} contentLayout="edge-to-edge">
            <CertificationHierarchyTabContent
              runId={runId}
              ianaTimeZone={ianaTimeZone}
              initialOrphanCount={run.orphanCount ?? 0}
            />
          </Tab>
        )}

        {(
          <Tab name="accounts" label="Descubrimiento por conector" icon={<Users className="w-4 h-4 shrink-0" />} hidden={!canReadDiscovery} contentLayout="edge-to-edge">
            <div className="flex h-full min-h-0 min-w-0 flex-1 flex-col">
              <AccountDiscoveryRunPanel
                key={`discovery:${runId}`}
                runId={String(runId)}
                ianaTimeZone={ianaTimeZone}
                tabPanel
              />
            </div>
          </Tab>
        )}

        <Tab name="external-accesses" label="Accesos externos" icon={<KeyRound className="w-4 h-4 shrink-0" />} contentLayout="edge-to-edge">
          <div className="flex h-full min-h-0 min-w-0 flex-1 flex-col">
            <UnclassifiedExternalAccessesPanel
              key={`unclassified:${runId}`}
              runId={String(runId)}
              evidenceSources={detail.evidenceSources}
              tabPanel
            />
          </div>
        </Tab>

        <Tab name="timeline" label="Línea de tiempo" icon={<List className="w-4 h-4 shrink-0" />}>
          <div className="flex min-h-0 flex-1 flex-col pt-3">
            <CertificationTimelineTab
              runId={runId}
              ianaTimeZone={ianaTimeZone}
              enabled={activeTab === 'timeline'}
            />
          </div>
        </Tab>

        {(
          <Tab name="evidence" label="Evidencia" icon={<Database className="w-4 h-4 shrink-0" />}>
            <div className="flex h-full min-h-0 flex-1 flex-col gap-4 pt-3">
              <EvidenceSourcesPanel runId={String(runId)} rows={detail.evidenceSources} ianaTimeZone={ianaTimeZone} />
              <EvidencePackageSummary evidence={detail.certificationEvidencePackage} ianaTimeZone={ianaTimeZone} />
            </div>
          </Tab>
        )}
      </Tabs>

      <CertificationPersonAccessDrawer
        key={`${personDetail.selectedPerson?.person.personPublicId ?? 'closed'}:${personDrawerInitialTab}`}
        ianaTimeZone={ianaTimeZone}
        person={personDetail.selectedPerson}
        detail={personDetail.detail}
        loading={personDetail.detailLoading}
        error={personDetail.detailError}
        onRetry={personDetail.retryDetail}
        onClose={personDetail.closeDetail}
        onBeforeCloseChange={personDetail.registerDetailBeforeClose}
        initialTab={personDrawerInitialTab}
      />

      <PromptReasonDialog
        open={verifyDialogOpen}
        onClose={() => setVerifyDialogOpen(false)}
        title="Verificar ejecución"
        subtitle="Confirme la aprobación de esta ejecución. La verificación no cambia la cobertura, los errores ni los desvíos registrados."
        confirmLabel="Verificar"
        isProcessing={mutations.verifyRunMutation.isPending}
        onConfirm={handleVerifyConfirm}
      />
      </div>
    </PageContainer >
  );
}

function CertificationHierarchyTabContent({
  runId,
  ianaTimeZone,
  initialOrphanCount,
}: {
  runId: EntityId;
  ianaTimeZone: string;
  initialOrphanCount: number;
}) {
  const hierarchyEngine = useCertificationHierarchyEngine({
    runId: String(runId),
    initialLoadDepth: 0,
    initialExpandedDepth: 0,
    initialOrphanCount,
    allowLocalFallback: false,
  });

  return (
    <div className="flex h-full min-h-0 flex-1 flex-col overflow-hidden pt-3">
      <CertificationHierarchyTab
        runId={runId}
        ianaTimeZone={ianaTimeZone}
        engine={hierarchyEngine}
        loadingPolicy={HIERARCHY_LOADING_POLICY}
      />
    </div>
  );
}

function CertificationRunLoadingState({
  progress,
  terminal,
}: {
  progress: CertificationCampaignRunLiveProgressDto | null | undefined;
  terminal: boolean;
}) {
  const percent = Math.max(0, Math.min(100, Math.round(progress?.progressPercent ?? 0)));
  const message = progress?.progressMessage || 'Preparando la ejecución seleccionada…';
  const presentation = certificationProgressPresentation(percent);
  const progressStatus = String(progress?.status ?? '').trim().toLowerCase();
  const terminalProgress = progress?.isTerminal === true
    || ['completed', 'failed', 'cancelled'].includes(progressStatus);
  const observedActiveProgress = useRef(false);
  if (progress && !terminal && !terminalProgress) observedActiveProgress.current = true;
  const showMeasuredProgress = Boolean(progress)
    && ((!terminal && !terminalProgress) || observedActiveProgress.current);
  const displayedPercent = observedActiveProgress.current && progressStatus === 'completed'
    ? 100
    : percent;

  return <div className="flex h-full min-h-[420px] w-full flex-col px-5 py-4">
    <CertificationRunOverviewIndicators overview={null} incidentCount={0} loading />
    <div
      className="flex flex-1 flex-col items-center justify-center gap-3 text-center text-secondary-color"
      role="status"
      aria-live="polite"
    >
      {showMeasuredProgress
        ? <OperationalProgressCell percent={displayedPercent} current={progress?.progressCurrent} total={progress?.progressTotal}
          countLabel={presentation.countLabel} phaseLabel={presentation.phaseLabel} message={message}
          className="max-w-sm" />
        : <Loader2 className="size-5 animate-spin text-secondary-color" aria-hidden="true" />}
      <span className="text-xs font-medium text-subtitle-color">{message}</span>

    </div>
  </div>;
}

export function KpiOverviewSection({
  compliancePct,
  compliant,
  evaluated,
  deviations,
  certificationEvidencePackage,
  complianceGaugeTheme,
}: {
  compliancePct: number;
  compliant: number;
  evaluated: number;
  deviations: number;
  certificationEvidencePackage?: { packageNumber?: string; status?: string } | null;
  complianceGaugeTheme?: { bgClassName: string; inactiveTickColor: string };
}) {
  const theme = complianceGaugeTheme ?? getTickGaugeTheme(compliancePct, evaluated);

  return (
    <div className="grid grid-cols-1 sm:grid-cols-2 lg:grid-cols-4 gap-6 w-full items-end">
      <TickGaugeCard
        title="Cumplimiento"
        percentage={compliancePct}
        label="accesos conformes"
        footerLabel="Resultado de la ejecución"
        footerMeta={`${compliant.toLocaleString('es-AR')} / ${evaluated.toLocaleString('es-AR')}`}
        className="h-full"
        bgClassName={theme.bgClassName}
        inactiveTickColor={theme.inactiveTickColor}
      />

      <KpiStatCard
        title="Accesos evaluados"
        value={evaluated.toLocaleString('es-AR')}
        description="Accesos con resultado"
        variant="bordered"
        className="bg-gray-100/80 border-transparent /80 h-44"
      />

      <KpiStatCard
        title="Desvíos detectados"
        value={deviations.toLocaleString('es-AR')}
        description="Desvíos que requieren atención"
        variant="bordered"
        className="bg-gray-100/80 border-transparent /80 h-44"
      />

      <KpiStatCard
        title="Paquete de evidencia"
        value={certificationEvidencePackage?.packageNumber || 'Generado'}
        description={certificationEvidencePackage?.status || 'Sellado y auditado'}
        variant="bordered"
        className="bg-gray-100/80 border-transparent /80 h-44"
      />
    </div>
  );
}
