import type { DashboardListItemProps } from '@/shared/ui/Dashboard/DashboardListItem';

export type DashboardRangeMode = 'today' | '7d' | '30d' | 'custom';

export interface DashboardDateRange {
  mode: DashboardRangeMode;
  from: string;
  to: string;
}

export type WorkerOperationalState =
  | 'running'
  | 'paused'
  | 'stalled'
  | 'offline'
  | 'waiting'
  | 'unknown';

export type OperationalIncidentSource =
  | 'connector'
  | 'remediation'
  | 'worker'
  | 'scheduled-job';

export interface DashboardIncident {
  id: string;
  source: OperationalIncidentSource;
  occurredAt: string;
  title: string;
  description: string;
}

export interface DashboardIncidentSummary {
  source: OperationalIncidentSource;
  incidentCount: number;
  affectedEntityCount: number;
  latestIncident: DashboardIncident;
}

export interface KpiMetricItem {
  title: string;
  value: string | number;
  description: string;
  badge?: {
    label: string;
    variant?: 'default' | 'neutral' | 'warning' | 'danger' | 'success';
  };
  badgePosition?: 'top' | 'bottom';
  to?: string;
}

export interface AttentionAlert {
  id: string;
  /** Identifica la ocurrencia concreta para no anunciarla nuevamente tras haber sido vista. */
  occurrenceKey: string;
  title: string;
  description: string;
  severity: 'danger' | 'warning' | 'info';
  actionLabel: string;
  actionTo: string;
  actionState?: unknown;
}

export interface DashboardExecutiveKpis {
  persons: KpiMetricItem;
  accounts: KpiMetricItem;
  criticalDeviations: KpiMetricItem;
  verificationAndRemediation: KpiMetricItem;
  workerQueue: KpiMetricItem;
  ownershipExceptions: KpiMetricItem;
}

export interface DashboardSeverityItem {
  severity: 'Critical' | 'High' | 'Medium' | 'Low';
  label: string;
  count: number;
  percentage: number;
  colorClass: string;
}

export interface DashboardGovernanceData {
  campaignItems: DashboardListItemProps[];
  totalCampaigns: number;
  deviationItems: DashboardListItemProps[];
  severityItems: DashboardSeverityItem[];
  totalDeviations: number;
}

export interface DashboardTaskPipelineData {
  total: number;
  pending: number;
  running: number;
  verifying: number;
  completed: number;
  failed: number;
  cancelledOrRejected: number;
  completionPercentage: number;
}

export interface DashboardTaskProgressData {
  accessOperations: DashboardTaskPipelineData;
  modelChanges: DashboardTaskPipelineData;
}

export type DashboardTaskPipelineView = keyof DashboardTaskProgressData;

export interface CompactWorkerState {
  state: WorkerOperationalState;
  stateLabel: string;
  workersOnline: number | null;
  heartbeatRelativeText: string;
  runningProcesses: DashboardWorkerProcessItem[];
  monitorUrl: string;
  logsUrl: string;
  stalledMessage?: string;
}

export interface DashboardWorkerProcessItem {
  id: string;
  title: string;
  subtitle: string;
  progress: number;
  total?: number;
  completed?: number;
  to: string;
  state?: unknown;
}

export interface ConnectorIncidentItem {
  id: string;
  runNumber: string;
  connectorId: string | null;
  connectorName: string;
  status: string;
  startedAt: string;
  finishedAt: string | null;
  timeAgo: string;
  errorCount: number;
  warningCount: number;
  summary: string;
  hasUsefulSummary: boolean;
  actionUrl: string;
  actionState?: unknown;
}

export interface DashboardOperationsData {
  workerCompact: CompactWorkerState;
  errorItems: DashboardListItemProps[];
  totalErrors: number;
  errorCardTitle: string;
  connectorIncidents: ConnectorIncidentItem[];
}
