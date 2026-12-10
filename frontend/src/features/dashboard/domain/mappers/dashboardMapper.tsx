import { ShieldAlert } from 'lucide-react';
import type {
  WorkbenchDashboard,
  WorkerQueueMetrics,
} from '../types/dashboardApiTypes';
import type {
  DashboardGovernanceData,
  DashboardOperationsData,
  DashboardTaskProgressData,
  OperationalIncidentSource,
} from '../types/dashboardViewModels';
import type { PillVariant } from '@/shared/ui/Pill/Pill';
import {
  mapToCampaignListItems,
  mapToDeviationSeverityItems,
} from './dashboardGovernanceMapper';
import {
  mapToAttentionAlerts,
  mapToConnectorIncidents,
  mapToOperationalErrorItems,
} from './dashboardIncidentMapper';
import { mapToCompactWorkerState } from './dashboardWorkerMapper';
import { mapToDashboardTaskProgress } from './dashboardTaskProgressMapper';

export {
  mapToCampaignListItems,
  mapToDeviationSeverityItems,
} from './dashboardGovernanceMapper';
export {
  getConnectorExecutionCapability,
  mapToAttentionAlerts,
  mapToConnectorIncidents,
  mapToOperationalErrorItems,
} from './dashboardIncidentMapper';
export { mapToExecutiveKpis } from './dashboardKpiMapper';
export { mapToDashboardTaskProgress } from './dashboardTaskProgressMapper';
export {
  computeWorkerOperationalState,
  mapToCompactWorkerState,
} from './dashboardWorkerMapper';

/** Compone el modelo de pantalla a partir de mappers de dominio especializados. */
export function mapToDashboardData(
  workbench: WorkbenchDashboard,
  workerQueue: WorkerQueueMetrics | null,
): {
  governance: DashboardGovernanceData;
  operations: DashboardOperationsData;
  taskProgress: DashboardTaskProgressData;
} {
  const alerts = mapToAttentionAlerts(workbench, workerQueue);
  const representedSources = new Set<OperationalIncidentSource>();
  if (alerts.some((alert) => alert.id === 'connector-errors')) {
    representedSources.add('connector');
  }
  if (alerts.some((alert) => alert.id === 'remediation-errors')) {
    representedSources.add('remediation');
  }
  if (alerts.some((alert) => alert.id === 'worker-failures')) {
    representedSources.add('worker');
  }

  const campaignItems = mapToCampaignListItems(workbench.campaigns);
  const deviationItems = workbench.deviationsBySeverity.map((row) => ({
    id: row.severity,
    icon: <ShieldAlert className="w-3.5 h-3.5 text-zinc-500" />,
    title: `Desvíos ${row.severity}`,
    subtitle: `${row.count} desvíos`,
    tag: row.severity,
    tagTone: 'amber' as PillVariant,
    to: '/accessdeviations',
  }));
  const severityItems = mapToDeviationSeverityItems(workbench.deviationsBySeverity);
  const errorItems = mapToOperationalErrorItems(
    workbench,
    workerQueue,
    representedSources,
  );

  return {
    governance: {
      campaignItems,
      totalCampaigns: workbench.kpis.campaignsTotal,
      deviationItems,
      severityItems,
      totalDeviations: workbench.kpis.deviationsOpen,
    },
    operations: {
      workerCompact: mapToCompactWorkerState(workerQueue, workbench.campaigns),
      errorItems,
      totalErrors: errorItems.length,
      errorCardTitle:
        representedSources.size > 0
          ? 'Otros errores operativos'
          : 'Errores operativos recientes',
      connectorIncidents: mapToConnectorIncidents(workbench),
    },
    taskProgress: mapToDashboardTaskProgress(workbench.accessTaskProgress),
  };
}
