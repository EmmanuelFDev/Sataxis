import { TooltipIconButton } from '@/components/TooltipIconButton';
import { TriangleAlert } from 'lucide-react';
import { useEffect, useState } from 'react';

import { notifyError, notifyWarning } from '@/shared/hooks/useToastNotification';
import { BreadcrumbActions } from '@/shared/ui/Breadcrumbs/Breadcrumbs';
import { RefreshButton } from '@/shared/ui/Buttons/RefreshButton';
import { PageContainer } from '@/shared/ui/PageContainer/PageContainer';
import { PageHeader } from '@/shared/ui/PageHeader/PageHeader';
import { EmptyState } from '@/shared/ui/EmptyState';
import {
  DashboardAlertsDrawer,
  DashboardAttentionBanner,
  DashboardGovernanceSection,
  DashboardIncidentsDrawer,
  DashboardKpiGrid,
  DashboardOperationsSection,
  DashboardRangeFilter,
  DashboardTaskPipeline,
  DashboardTaskProgressSidebar,
} from '../components';
import { useDashboardData } from '../hooks/useDashboardData';
import { useCanReadExecutiveDashboard } from '../hooks/useCanReadExecutiveDashboard';

import { ACCESS_CHANGE_TASK_TAB_LABELS, accessChangeTasksTabNavigation } from '@/features/access-change-tasks/domain/accessChangeTasksNavigation';
import type {
  AttentionAlert,
  DashboardTaskPipelineView,
} from '../domain/types/dashboardViewModels';

const DISMISSED_DASHBOARD_ALERTS_STORAGE_KEY = 'sataxis.dashboard.dismissed-alerts.v1';

function readDismissedDashboardAlerts() {
  try {
    const stored = window.localStorage.getItem(DISMISSED_DASHBOARD_ALERTS_STORAGE_KEY);
    const parsed = stored ? JSON.parse(stored) : [];
    return new Set<string>(Array.isArray(parsed) ? parsed.filter(value => typeof value === 'string') : []);
  } catch {
    return new Set<string>();
  }
}

function persistDismissedDashboardAlerts(keys: Set<string>) {
  try {
    window.localStorage.setItem(
      DISMISSED_DASHBOARD_ALERTS_STORAGE_KEY,
      JSON.stringify(Array.from(keys).slice(-100)),
    );
  } catch {
    // El almacenamiento local puede estar bloqueado; la sesión actual sigue funcionando.
  }
}

/**
 * DashboardPage: Tablero de control ejecutivo de SATAxis.
 * Prioriza riesgos, bloqueos y acción inmediata con arquitectura estricta y contratos Zod.
 */
export function DashboardPage() {
  const canRead = useCanReadExecutiveDashboard();
  if (canRead) return <AuthorizedDashboardPage />;

  return (
    <PageContainer>
      <PageHeader title="Tablero de control" />
      <EmptyState
        className="flex-1"
        title="Sin indicadores disponibles"
        description="Podés acceder a las opciones habilitadas desde el menú."
      />
    </PageContainer>
  );
}

function AuthorizedDashboardPage() {
  const [isIncidentsDrawerOpen, setIsIncidentsDrawerOpen] = useState(false);
  const [isAlertsDrawerOpen, setIsAlertsDrawerOpen] = useState(false);
  const [dismissedBannerKeys, setDismissedBannerKeys] = useState<Set<string>>(
    readDismissedDashboardAlerts,
  );
  const [taskPipelineView, setTaskPipelineView] = useState<DashboardTaskPipelineView>(
    'accessOperations',
  );

  const {
    alerts,
    kpis,
    governance,
    operations,
    taskProgress,
    isLoading,
    isRefreshing,
    workbenchError,
    workerError,
    workerDataOutdated,
    rangeMode,
    setRangeMode,
    rangeFrom,
    setRangeFrom,
    rangeTo,
    setRangeTo,
    refresh,
  } = useDashboardData();
  const alertPeriodKey = rangeMode === 'custom'
    ? `${rangeMode}:${rangeFrom}:${rangeTo}`
    : rangeMode;
  const centralAlert = alerts.filter(alert => !dismissedBannerKeys.has(
    `${alertPeriodKey}:${alert.occurrenceKey}`,
  )).sort(
    (left, right) => severityPriority(left.severity) - severityPriority(right.severity),
  )[0];
  const selectedTaskPipeline = taskProgress?.[taskPipelineView] ?? null;
  const selectedTaskPipelinePresentation = taskPipelineView === 'accessOperations'
    ? {
      title: 'Distribución de operaciones de acceso',
      ...accessChangeTasksTabNavigation('access'),
    }
    : {
      title: `Distribución de ${ACCESS_CHANGE_TASK_TAB_LABELS.model.toLowerCase()}`,
      ...accessChangeTasksTabNavigation('model'),
    };

  const handleAlertsOpenChange = (open: boolean) => {
    setIsAlertsDrawerOpen(open);
  };

  const handleAlertAction = (alert: AttentionAlert) => {
    dismissBanner(alert);
    setIsAlertsDrawerOpen(false);
    if (alert.id === 'connector-errors') setIsIncidentsDrawerOpen(true);
  };
  const dismissBanner = (alert: AttentionAlert) => {
    const dismissalKey = `${alertPeriodKey}:${alert.occurrenceKey}`;
    setDismissedBannerKeys(keys => {
      const nextKeys = new Set([...keys, dismissalKey]);
      persistDismissedDashboardAlerts(nextKeys);
      return nextKeys;
    });
  };

  // Notificaciones toast ante errores de red o disponibilidad sin ensuciar la UI del tablero
  useEffect(() => {
    if (workbenchError) {
      notifyError(workbenchError, 'Error al consultar el tablero');
    }
  }, [workbenchError]);

  useEffect(() => {
    if (workerError && !workbenchError) {
      notifyWarning(
        `Información del Worker no disponible temporalmente (${workerError}). El tablero continúa operando con datos de gobernanza.`,
        'Worker temporalmente no disponible',
      );
    }
  }, [workerError, workbenchError]);

  return (
    <PageContainer className="w-full flex-1 flex flex-col p-6 lg:p-6 gap-5 animate-in fade-in duration-200 mb-8 select-none">
      {/* Acción de actualizar en el breadcrumb superior con comunicación discreta de frescura */}
      <BreadcrumbActions>
        <div className="flex items-center gap-3">
          {/*   <DataFreshness
            updatedAt={dataUpdatedAt}
            isRefreshing={isRefreshing}
            className="hidden sm:inline-flex"
          /> */}
          <div className="relative">
            <TooltipIconButton
              tooltipText="Ver alertas del tablero"
              onClick={() => handleAlertsOpenChange(true)}
              className="relative"
            >
              <TriangleAlert className="w-4 h-4" />
            </TooltipIconButton>
          </div>
          <RefreshButton
            loading={isRefreshing}
            onRefresh={() => void refresh()}
            disabled={isLoading || isRefreshing}
            label="Actualizar datos del tablero"
            loadingLabel="Actualizando..."
          />
        </div>
      </BreadcrumbActions>

      {/* 1. Header Ejecutivo del Dashboard con filtro PillGroup de período */}
      <PageHeader
        padding="px-0 pt-0 pb-0"
        title="Tablero de control"
        description="Monitoreo ejecutivo de riesgos, gobernanza de accesos y estado operativo"
        actions={
          <DashboardRangeFilter
            mode={rangeMode}
            from={rangeFrom}
            to={rangeTo}
            onModeChange={setRangeMode}
            onFromChange={setRangeFrom}
            onToChange={setRangeTo}
          />
        }
      />

      {/* 2. Banner de atención si existe una alerta prioritaria */}
      {centralAlert && (
        <DashboardAttentionBanner
          alert={centralAlert}
          isLoading={isLoading}
          onSeen={() => dismissBanner(centralAlert)}
          onDismiss={() => dismissBanner(centralAlert)}
          onAction={
            centralAlert.id === 'connector-errors'
              ? () => handleAlertAction(centralAlert)
              : undefined
          }
        />
      )}

      {/* 3. Avance seleccionado junto a KPIs, pipeline, campañas y procesos */}
      <section className="flex flex-col xl:flex-row gap-4 items-start w-full">
        <DashboardTaskProgressSidebar
          data={taskProgress}
          severityItems={governance?.severityItems ?? null}
          value={taskPipelineView}
          onValueChange={setTaskPipelineView}
          isLoading={isLoading}
        />

        <div className="flex-1 flex flex-col gap-4 min-w-0 w-full">
          {/* Contenedor blanco: KPIs y distribución del pipeline */}
          <section className="max-w-full h-fit w-full bg-white p-4 rounded-3xl flex flex-col gap-3">
            <DashboardKpiGrid kpis={kpis} isLoading={isLoading} />
            <div className="bg-gray-100/80 p-2 rounded-3xl">
              {selectedTaskPipeline ? (
                <DashboardTaskPipeline
                  title={selectedTaskPipelinePresentation.title}
                  data={selectedTaskPipeline}
                  to={selectedTaskPipelinePresentation.to}
                  state={selectedTaskPipelinePresentation.state}
                />
              ) : (
                <div className="h-32 rounded-2xl background-muted animate-pulse" />
              )}
            </div>
          </section>

          {/* Campañas de certificación y Procesos en ejecución juntos */}
          <section className="grid grid-cols-1 lg:grid-cols-2 gap-4 items-stretch w-full bg-white p-4 rounded-3xl">
            <div className="w-full bg-gray-100/80 p-4 rounded-3xl h-full flex flex-col">
              <DashboardGovernanceSection governance={governance} isLoading={isLoading} />
            </div>
            <div className="w-full bg-gray-100/80 p-4 rounded-3xl h-full flex flex-col">
              <DashboardOperationsSection
                operations={operations}
                isLoading={isLoading}
                workerDataOutdated={workerDataOutdated}
              />
            </div>
          </section>

        </div>
      </section>

      {/* 6. Drawer de Incidentes Operativos Recientes */}
      <DashboardIncidentsDrawer
        open={isIncidentsDrawerOpen}
        onOpenChange={setIsIncidentsDrawerOpen}
        incidents={operations?.connectorIncidents ?? []}
      />
      <DashboardAlertsDrawer
        open={isAlertsDrawerOpen}
        onOpenChange={handleAlertsOpenChange}
        alerts={alerts}
        onAction={handleAlertAction}
      />
    </PageContainer>
  );
}

export default DashboardPage;

function severityPriority(severity: AttentionAlert['severity']): number {
  if (severity === 'danger') return 0;
  if (severity === 'warning') return 1;
  return 2;
}
