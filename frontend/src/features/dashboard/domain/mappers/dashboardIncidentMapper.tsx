import { AlertTriangle } from 'lucide-react';
import type { DashboardListItemProps } from '@/shared/ui/Dashboard/DashboardListItem';
import type {
  WorkbenchDashboard,
  WorkerQueueMetrics,
} from '../types/dashboardApiTypes';
import type {
  AttentionAlert,
  ConnectorIncidentItem,
  OperationalIncidentSource,
} from '../types/dashboardViewModels';
import { computeWorkerOperationalState } from './dashboardWorkerMapper';
import { accessChangeTasksTabNavigation } from '@/features/access-change-tasks/domain/accessChangeTasksNavigation';
import { scheduledJobNavigation } from '@/features/worker-operations/domain/scheduledProcessesNavigation';
import { connectorNavigation } from '@/features/connectors/domain/connectorsNavigation';
import { connectorExecutionSummary } from '@/shared/diagnostics/externalOperationDiagnostic';

const DASHBOARD_ALERT_SUMMARY_MAX_LENGTH = 180;
const ACCESS_REMEDIATION_NAVIGATION = accessChangeTasksTabNavigation('access');

function formatRelativeTime(dateStr?: string | null): string {
  if (!dateStr) return '—';
  const diffMs = Date.now() - new Date(dateStr).getTime();
  if (diffMs < 0 || Number.isNaN(diffMs)) return 'Recientemente';
  const diffSeconds = Math.floor(diffMs / 1000);
  if (diffSeconds < 60) return `hace ${diffSeconds} s`;
  const diffMinutes = Math.floor(diffSeconds / 60);
  if (diffMinutes < 60) return `hace ${diffMinutes} min`;
  return `hace ${Math.floor(diffMinutes / 60)} h`;
}

function truncateAlertSummary(value: string): string {
  if (value.length <= DASHBOARD_ALERT_SUMMARY_MAX_LENGTH) return value;
  const candidate = value.slice(0, DASHBOARD_ALERT_SUMMARY_MAX_LENGTH + 1);
  const lastSpace = candidate.lastIndexOf(' ');
  const cutoff = lastSpace >= DASHBOARD_ALERT_SUMMARY_MAX_LENGTH * 0.7
    ? lastSpace
    : DASHBOARD_ALERT_SUMMARY_MAX_LENGTH;
  return `${value.slice(0, cutoff).trimEnd()}…`;
}

function getRunNumberDisplay(runNumber: string): string {
  return runNumber.startsWith('#') ||
    runNumber.startsWith('RUN-') ||
    runNumber.startsWith('CONN-')
    ? runNumber
    : `#${runNumber}`;
}

function getConnectorSummary(summary: string | null, status: string, errorCount: number): {
  text: string;
  isGeneric: boolean;
} {
  const rawSummary = connectorExecutionSummary(status, summary, errorCount);
  const normalizedSummary = rawSummary.toLowerCase();
  const isGeneric =
    rawSummary !== summary?.trim() ||
    normalizedSummary === 'failed' ||
    normalizedSummary === 'error' ||
    normalizedSummary === 'finalizó con errores' ||
    normalizedSummary === 'ejecución fallida';

  return {
    text: isGeneric
      ? 'La ejecución registró errores. Abrí la salida del Conector para consultar el diagnóstico.'
      : rawSummary,
    isGeneric,
  };
}

function getWorkerFailureCopy(
  workbench: WorkbenchDashboard,
  failureCount: number,
): { title: string; description: string } {
  const failureLabel = failureCount === 1 ? 'fallo' : 'fallos';
  const isToday = workbench.range.key === 'today';

  return {
    title: isToday
      ? `${failureCount} ${failureLabel} en Worker hoy`
      : `${failureCount} ${failureLabel} en Worker en el período vigente`,
    description: isToday
      ? 'Se registraron tareas fallidas en el motor de ejecución durante la jornada.'
      : 'Se registraron tareas fallidas en el motor de ejecución durante el período seleccionado.',
  };
}

/** Determina la capacidad operativa de un conector sin interpretar configurationJson. */
export function getConnectorExecutionCapability(connector: {
  readOnlyMode: boolean;
  supportsRemediation: boolean;
}): string {
  if (connector.readOnlyMode) return 'Solo lectura';
  if (connector.supportsRemediation) return 'Remediación habilitada';
  return 'Sin capacidad de ejecución informada';
}

/** Construye únicamente alertas que requieren atención del usuario. */
export function mapToAttentionAlerts(
  workbench: WorkbenchDashboard,
  workerQueue: WorkerQueueMetrics | null,
): AttentionAlert[] {
  const alerts: AttentionAlert[] = [];
  const hasHeartbeat = Boolean(workerQueue?.lastHeartbeatAt);
  const isHeartbeatStale =
    workerQueue?.lastHeartbeatAt &&
    Date.now() - new Date(workerQueue.lastHeartbeatAt).getTime() > 5 * 60 * 1000;

  if (workerQueue && (!hasHeartbeat || isHeartbeatStale) && workerQueue.workersOnline === 0) {
    alerts.push({
      id: 'worker-offline',
      occurrenceKey: `worker-offline:${workerQueue.lastHeartbeatAt ?? 'without-heartbeat'}`,
      title: 'Worker sin conexión (Offline)',
      description: 'El motor de ejecución no reporta latidos recientes ni workers activos.',
      severity: 'danger',
      actionLabel: 'Abrir monitor',
      actionTo: '/worker-operations',
    });
  }

  if (workerQueue && (workerQueue.processingPaused ?? workerQueue.settings?.paused) && workerQueue.pending > 0) {
    alerts.push({
      id: 'worker-paused-with-backlog',
      occurrenceKey: 'worker-paused-with-backlog',
      title: `Procesamiento pausado — ${workerQueue.pending} tareas no avanzarán`,
      description: 'La pausa es administrativa, pero existe trabajo pendiente que no será procesado hasta reactivar el Worker.',
      severity: 'warning',
      actionLabel: 'Abrir monitor',
      actionTo: '/worker-operations',
    });
  }

  if (computeWorkerOperationalState(workerQueue).state === 'stalled') {
    alerts.push({
      id: 'worker-stalled',
      occurrenceKey: 'worker-stalled',
      title: 'Tareas disponibles sin procesar en el Worker',
      description: 'El Worker tiene tareas disponibles que no están siendo procesadas.',
      severity: 'warning',
      actionLabel: 'Abrir monitor',
      actionTo: '/worker-operations',
    });
  }

  const remediationErrors = workbench.errors.accessRemediationTasks;
  if (remediationErrors.length > 0) {
    alerts.push({
      id: 'remediation-errors',
      occurrenceKey: `remediation-errors:${remediationErrors[0]?.id ?? 'active'}`,
      title: `${remediationErrors.length} ${remediationErrors.length === 1 ? 'remediación fallida' : 'remediaciones fallidas'}`,
      description: 'Se detectaron errores en la ejecución técnica de tareas de remediación.',
      severity: 'danger',
      actionLabel: 'Ver remediaciones',
      actionTo: ACCESS_REMEDIATION_NAVIGATION.to,
      actionState: ACCESS_REMEDIATION_NAVIGATION.state,
    });
  }

  const connectorErrors = workbench.errors.connectors;
  if (connectorErrors.length > 0) {
    const connectorMap = new Map(
      workbench.connectors.map((connector) => [
        connector.id,
        connector.name || connector.code || 'Conector',
      ]),
    );
    const latestRun = connectorErrors[0];
    const latestConnectorName = latestRun.connectorId
      ? (connectorMap.get(latestRun.connectorId) ?? 'Conector')
      : 'Conector';
    const summary = getConnectorSummary(latestRun.summary, latestRun.status, latestRun.errorCount);
    const navigation = latestRun.connectorId
      ? connectorNavigation(latestRun.connectorId)
      : { to: '/connectors', state: undefined };

    alerts.push({
      id: 'connector-errors',
      occurrenceKey: `connector-errors:${latestRun.id}`,
      title: `${connectorErrors.length} ${connectorErrors.length === 1 ? 'ejecución fallida de conector' : 'ejecuciones fallidas'}`,
      description: `Última: ${latestConnectorName} — ${getRunNumberDisplay(latestRun.runNumber)} · ${truncateAlertSummary(summary.text)}`,
      severity: 'danger',
      actionLabel: 'Ver incidentes',
      actionTo: navigation.to,
      actionState: navigation.state,
    });
  }

  const criticalDeviations = workbench.kpis.deviationsCritical;
  if (criticalDeviations > 0) {
    alerts.push({
      id: 'critical-deviations',
      occurrenceKey: 'critical-deviations',
      title: `${criticalDeviations} ${criticalDeviations === 1 ? 'desvío crítico o alto' : 'desvíos críticos o altos'}`,
      description: 'Existen desvíos con severidad crítica o alta sin resolver en el catálogo.',
      severity: 'danger',
      actionLabel: 'Resolver desvíos',
      actionTo: '/accessdeviations',
    });
  }

  if (workerQueue && workerQueue.failedToday > 0 && !alerts.some((alert) => alert.id === 'worker-offline')) {
    const copy = getWorkerFailureCopy(workbench, workerQueue.failedToday);
    alerts.push({
      id: 'worker-failures',
      occurrenceKey: `worker-failures:${workerQueue.failedToday}`,
      title: copy.title,
      description: copy.description,
      severity: 'warning',
      actionLabel: 'Ver logs',
      actionTo: '/worker-logs',
    });
  }

  return alerts;
}

/** Mapea errores operativos que no están ya representados por un banner. */
export function mapToOperationalErrorItems(
  workbench: WorkbenchDashboard,
  workerQueue: WorkerQueueMetrics | null,
  representedSources?: ReadonlySet<OperationalIncidentSource>,
): DashboardListItemProps[] {
  const items: DashboardListItemProps[] = [];

  if (!representedSources?.has('remediation')) {
    for (const remediation of workbench.errors.accessRemediationTasks) {
      items.push({
        id: `err-rem-${remediation.id}`,
        icon: <AlertTriangle className="w-3.5 h-3.5 text-rose-500" />,
        title: `Remediación fallida (${remediation.taskNumber})`,
        subtitle: remediation.errorMessage || remediation.recommendedAction || 'Error en ejecución de remediación',
        tag: 'Remediación',
        tagTone: 'rose',
        to: ACCESS_REMEDIATION_NAVIGATION.to,
        state: ACCESS_REMEDIATION_NAVIGATION.state,
      });
    }
  }

  if (!representedSources?.has('connector')) {
    const connectorMap = new Map(
      workbench.connectors.map((connector) => [
        connector.id,
        connector.name || connector.code || 'Conector',
      ]),
    );

    for (const connectorRun of workbench.errors.connectors) {
      const connectorName = connectorRun.connectorId
        ? (connectorMap.get(connectorRun.connectorId) ?? 'Conector')
        : 'Conector';
      const summary = getConnectorSummary(connectorRun.summary, connectorRun.status, connectorRun.errorCount);
      const navigation = connectorRun.connectorId
        ? connectorNavigation(connectorRun.connectorId)
        : { to: '/connectors', state: undefined };

      items.push({
        id: `err-conn-${connectorRun.id}`,
        icon: <AlertTriangle className="w-3.5 h-3.5 text-rose-500" />,
        title: `${connectorName} — ${getRunNumberDisplay(connectorRun.runNumber)}`,
        subtitle: summary.text,
        tag: 'Conector',
        tagTone: 'rose',
        to: navigation.to,
        state: navigation.state,
      });
    }
  }

  if (!representedSources?.has('worker') && workerQueue && workerQueue.failedToday > 0) {
    const copy = getWorkerFailureCopy(workbench, workerQueue.failedToday);
    items.push({
      id: 'err-worker-failed',
      icon: <AlertTriangle className="w-3.5 h-3.5 text-amber-500" />,
      title: copy.title,
      subtitle: copy.description,
      tag: 'Worker',
      tagTone: 'amber',
      to: '/worker-operations',
    });
  }

  if (!representedSources?.has('scheduled-job')) {
    for (const job of workbench.errors.scheduled) {
      const navigation = scheduledJobNavigation(job.id, 'view', 'result');
      items.push({
        id: `err-job-${job.id}`,
        icon: <AlertTriangle className="w-3.5 h-3.5 text-amber-500" />,
        title: 'Error en tarea programada',
        subtitle: job.resultMessage || 'Fallo en ejecución del proceso',
        tag: 'Proceso',
        tagTone: 'amber',
        to: navigation.to,
        state: navigation.state,
      });
    }
  }

  return items;
}

/** Conserva el detalle técnico completo para el Drawer de incidentes. */
export function mapToConnectorIncidents(
  workbench: WorkbenchDashboard,
): ConnectorIncidentItem[] {
  const connectorMap = new Map(
    workbench.connectors.map((connector) => [
      connector.id,
      connector.name || connector.code || 'Conector',
    ]),
  );

  return workbench.errors.connectors.map((connectorRun) => {
    const connectorName = connectorRun.connectorId
      ? (connectorMap.get(connectorRun.connectorId) ?? 'Conector')
      : 'Conector';
    const summary = getConnectorSummary(connectorRun.summary, connectorRun.status, connectorRun.errorCount);
    const navigation = connectorRun.connectorId
      ? connectorNavigation(connectorRun.connectorId)
      : { to: '/connectors', state: undefined };

    return {
      id: connectorRun.id,
      runNumber: getRunNumberDisplay(connectorRun.runNumber),
      connectorId: connectorRun.connectorId,
      connectorName,
      status:
        ['failed', 'error'].includes(connectorRun.status.toLowerCase())
          ? 'Error'
          : connectorRun.errorCount > 0
            ? 'Con errores'
            : connectorRun.status || 'Error',
      startedAt: connectorRun.startedAt,
      finishedAt: connectorRun.finishedAt,
      timeAgo: formatRelativeTime(connectorRun.startedAt),
      errorCount: connectorRun.errorCount,
      warningCount: connectorRun.warningCount,
      summary: summary.text,
      hasUsefulSummary: !summary.isGeneric,
      actionUrl: navigation.to,
      actionState: navigation.state,
    };
  });
}
