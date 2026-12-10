import { useResourcePermission } from '@/features/auth/AuthContext';
import { FeedbackMessages } from '@/shared/components/FeedbackMessages';
import { IconBadge } from '@/components/svgIcon/svgIcon';
import { PageContainer } from '@/shared/ui/PageContainer/PageContainer';
import { PageHeader } from '@/shared/ui/PageHeader/PageHeader';
import { BreadcrumbActionGroup, BreadcrumbActions } from '@/shared/ui/Breadcrumbs/Breadcrumbs';
import { Tab, Tabs } from '@/shared/ui/Tabs/Tabs';
import { WORKER_OPERATIONS_LABEL } from '@/shared/constants/workerNavigationLabels';
import { BarChart3, ListFilter, Server, Terminal, Workflow } from 'lucide-react';
import { useMemo, useState, useEffect } from 'react';
import { useLocation } from 'react-router-dom';
import { RememberedViewStateScope } from '@/shared/hooks/useRememberedViewState';
import { WorkerActionDialog } from '../components/controls/WorkerActionDialog';
import { WorkerProcessingGroupButton } from '../components/controls/WorkerProcessingGroupButton';
import { WorkerActivityStatistics } from '../components/overview/WorkerActivityStatistics';
import { WorkerOperationsKpis } from '../components/overview/WorkerOperationsKpis';
import { WorkerQueueCatalog } from '../components/queue/WorkerQueueCatalog';
import { WorkerCommandsCatalog } from '../components/supervisor/WorkerCommandsCatalog';
import { WorkerNodesCatalog } from '../components/workers/WorkerNodesCatalog';
import { calculateExecutiveKpis } from '../domain/workerOperationMetrics';
import { useWorkerMetricsQuery } from '../hooks/useWorkerMetricsQuery';
import { useWorkerOperationsRealtime } from '../hooks/useWorkerOperationsRealtime';
import { useWorkerOperationsTabNavigation } from '../hooks/useWorkerAuxiliaryDetailNavigation';
import { useWorkerProcessingToggle } from '../hooks/useWorkerProcessingToggle';
import { useWorkerSettingsQuery } from '../hooks/useWorkerSettingsQuery';
import type { PageSizeProps } from '@/shared/pagination';

export function WorkerGlobalPauseNotice({ paused }: { paused: boolean }) {
  if (!paused) return null;

  return (
    <FeedbackMessages
      messages={[
        {
          key: 'worker-paused-notice',
          variant: 'warning',
          value:
            'La cola global está pausada. Los trabajos en cola permanecerán sin iniciar y pueden mostrar 0 % hasta reanudar el procesamiento.',
        },
      ]}
    />
  );
}

function normalizeStatusParam(statusParam?: string | null): string {
  if (!statusParam) return '';
  const normalized = statusParam.trim().toLowerCase();
  if (
    normalized === 'running' ||
    normalized === 'processing' ||
    normalized === 'en ejecución' ||
    normalized === 'en ejecucion' ||
    normalized === 'ejecución' ||
    normalized === 'ejecucion'
  ) {
    return 'Running';
  }
  if (normalized === 'queued' || normalized === 'en cola' || normalized === 'cola') {
    return 'Queued';
  }
  if (normalized === 'retry' || normalized === 'reintento') {
    return 'Retry';
  }
  if (normalized === 'paused' || normalized === 'pausado') {
    return 'Paused';
  }
  if (normalized === 'completed' || normalized === 'completado') {
    return 'Completed';
  }
  if (normalized === 'failed' || normalized === 'fallido') {
    return 'Failed';
  }
  if (normalized === 'cancelled' || normalized === 'cancelado') {
    return 'Cancelled';
  }
  return statusParam;
}

export function WorkerOperationsPage({ pageSize = 20 }: PageSizeProps) {
  const canRead = useResourcePermission('Worker.Read');
  if (!canRead) return <PageContainer><p role="status">No tenés permiso para consultar trabajos del Worker.</p></PageContainer>;
  return <WorkerOperationsContent pageSize={pageSize} />;
}

function WorkerOperationsContent({ pageSize }: Required<PageSizeProps>) {
  const location = useLocation();
  const { activeTab, selectTab } = useWorkerOperationsTabNavigation();

  const getInitialStatus = (): string => {
    const stateObj = location.state as { status?: string; filter?: string } | null;
    return normalizeStatusParam(stateObj?.status || stateObj?.filter);
  };

  const [queueStatusFilter, setQueueStatusFilter] = useState(getInitialStatus);

  useEffect(() => {
    const stateObj = location.state as { status?: string; filter?: string } | null;
    const targetStatus = stateObj?.status || stateObj?.filter
      ? normalizeStatusParam(stateObj.status || stateObj.filter)
      : '';
    if (targetStatus) {
      setQueueStatusFilter(targetStatus);
    }
  }, [location.state]);

  const canReadSettings = useResourcePermission('Worker.ReadSettings');
  const canReadMetrics = useResourcePermission('Worker.ReadMetrics');
  const canControl = useResourcePermission('Worker.ControlQueue');
  const tab = !canReadSettings && (activeTab === 'workers' || activeTab === 'commands')
    || !canReadMetrics && activeTab === 'statistics' ? 'jobs' : activeTab;
  const metricsQuery = useWorkerMetricsQuery();
  const settingsQuery = useWorkerSettingsQuery();

  const isPaused = Boolean(
    settingsQuery.data?.paused ?? metricsQuery.data?.processingPaused ?? metricsQuery.data?.settings?.paused
  );

  const processingToggle = useWorkerProcessingToggle({
    isPaused,
    settingsLoaded: canControl && Boolean(settingsQuery.data ?? metricsQuery.data),
  });

  // Suscripción Realtime (SignalR con fallback de polling e invalidación reactiva)
  useWorkerOperationsRealtime();

  const kpis = useMemo(() => {
    return calculateExecutiveKpis(
      metricsQuery.data ?? null,
      settingsQuery.data ?? null,
      processingToggle.isPaused
    );
  }, [metricsQuery.data, settingsQuery.data, processingToggle.isPaused]);

  const handleSelectRunning = () => {
    setQueueStatusFilter('Running');
    selectTab('jobs');
  };

  const handleTabChange = (value: string) => {
    const nextTab = value as typeof activeTab;
    selectTab(nextTab);
  };

  const processingBreadcrumbAction = canControl && (canReadSettings || canReadMetrics) ? (
    <WorkerProcessingGroupButton
      isPaused={processingToggle.isPaused}
      isLoading={processingToggle.isProcessing}
      onToggle={processingToggle.requestToggle}
    />
  ) : null;

  return (
    <RememberedViewStateScope>
      <PageContainer className="flex flex-col flex-1 h-full min-h-0 gap-2">
        <PageHeader
          BorderBottom={false}
          title={WORKER_OPERATIONS_LABEL}
          description="Seguimiento de trabajos enviados al Worker, sus colas, instancias y comandos de supervisión."
          icon={
            <IconBadge
              icon={<Workflow size={20} />}
              textColor="text-[#5088f6] h-[32px] w-[32px] p-[1px]"
              bgColor="bg-[#e4eafd]"
              className="shrink-0 rounded-lg"
            />
          }
        />

        {/* KPIs superiores ejecutivos */}
        {canReadMetrics && <div className='px-3 mt-0'>
          <WorkerOperationsKpis
            kpis={kpis}
            isLoading={metricsQuery.isFetching && !metricsQuery.data}
            onSelectRunning={handleSelectRunning}
          />
        </div>}

        {/* Aviso global cuando la cola está pausada */}



        {/* Tabs funcionales principales */}
        <div className="flex-1 flex flex-col min-h-0">
          <Tabs
            value={tab}
            onValueChange={handleTabChange}
            contentClassName="flex-1 flex flex-col min-h-0 pt-2"
            headerClassName='px-2 mx-0 mb-0'
            tabClassName='mb-0'
          >
            <Tab
              name="jobs"
              label="Trabajos"
              icon={<ListFilter className="w-4 h-4" />}
            >
              <div className="flex-1 flex flex-col min-h-0 h-full">
                <WorkerQueueCatalog
                  initialPageSize={pageSize}
                  key={queueStatusFilter}
                  initialStatusFilter={queueStatusFilter}
                  breadcrumbActionsSlot={processingBreadcrumbAction}
                />
              </div>
            </Tab>

            {canReadSettings && <Tab
              name="workers"
              label="Instancias"
              icon={<Server className="w-4 h-4" />}
            >
              <div className="flex-1 flex flex-col min-h-0 h-full">
                <WorkerNodesCatalog breadcrumbActionsSlot={processingBreadcrumbAction} />
              </div>
            </Tab>}

            {canReadSettings && <Tab
              name="commands"
              label="Supervisor"
              icon={<Terminal className="w-4 h-4" />}
            >
              <div className="flex-1 flex flex-col min-h-0 h-full">
                <WorkerCommandsCatalog initialPageSize={pageSize} breadcrumbActionsSlot={processingBreadcrumbAction} />
              </div>
            </Tab>}

            {canReadMetrics && <Tab
              name="statistics"
              label="Estadísticas"
              icon={<BarChart3 className="w-4 h-4" />}
            >
              <div className="flex-1 flex flex-col min-h-0 h-full space-y-4 overflow-y-auto pr-1">
                <div className="shrink-0">
                  <WorkerActivityStatistics
                    metrics={metricsQuery.data ?? null}
                    isLoading={metricsQuery.isLoading}
                  />
                </div>
                {/* <div className="flex-1 flex flex-col min-h-[350px]">
                <WorkerQueueDistribution
                  metrics={metricsQuery.data ?? null}
                  isLoading={metricsQuery.isFetching}
                />
              </div> */}
              </div>
            </Tab>}
          </Tabs>
        </div>

        <BreadcrumbActions>
          <BreadcrumbActionGroup>
            {processingBreadcrumbAction}
          </BreadcrumbActionGroup>
        </BreadcrumbActions>

        {/* Diálogo de confirmación para pausar/reanudar procesamiento */}
        <WorkerActionDialog
          isOpen={processingToggle.isDialogOpen}
          title={
            processingToggle.targetStatePaused
              ? 'Pausa global del procesamiento'
              : 'Reanudación global del procesamiento'
          }
          subtitle="La orden afectará a todos los workers y se registrará con motivo auditable."
          helperText={
            processingToggle.targetStatePaused
              ? 'Los workers no tomarán nuevos trabajos de la cola. Los trabajos actualmente en ejecución completarán su paso o checkpoint actual.'
              : 'Los workers retomarán inmediatamente la asignación y ejecución de trabajos pendientes.'
          }
          reason={processingToggle.reason}
          reasonMode={processingToggle.reasonMode}
          onReasonChange={processingToggle.setReason}
          onCancel={processingToggle.cancelToggle}
          onConfirm={processingToggle.confirmToggle}
          isProcessing={processingToggle.isProcessing}
          confirmLabel={
            processingToggle.targetStatePaused ? 'Pausar servicio' : 'Reanudar servicio'
          }
        />
      </PageContainer>
    </RememberedViewStateScope>
  );
}

export default WorkerOperationsPage;
