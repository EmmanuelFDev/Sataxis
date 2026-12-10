import { createElement } from 'react';
import {
  Activity,
  AlertCircle,
  Ban,
  CalendarClock,
  CheckCircle2,
  Clock,
  FilePlus2,
  Layers,
  LockKeyhole,
  ShieldAlert,
  XCircle,
  Zap,
} from 'lucide-react';
import {
  DATA_TABLE_GROUP_BACKGROUNDS,
  type DataTableRowGrouping,
  type DataTableGroupDefinition,
} from '@/shared/ui/DataTable';
import type { AccessRemediationGrouping, AccessRemediationTask } from './accessRemediationTask.types';
import { resolveRemediationOperationalStatus } from './accessRemediationTask.presentation';

export const REMEDIATION_GROUPING_OPTIONS = [
  { label: 'Estado', value: 'status' },
  { label: 'Tipo', value: 'type' },
  { label: 'Criticidad', value: 'severity' },
  { label: 'Campaña', value: 'campaign' },
  { label: 'Ninguna', value: 'none' },
];

export const REMEDIATION_STATUS_GROUPS: DataTableGroupDefinition[] = [
  {
    type: 'Created',
    title: 'Solicitadas',
    icon: createElement(FilePlus2, { className: 'size-3.5 text-amber-500' }),
    backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.warning,
  },
  {
    type: 'PendingApproval',
    title: 'Pendientes de aprobación',
    icon: createElement(ShieldAlert, { className: 'size-3.5 text-amber-500' }),
    backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.warning,
  },
  {
    type: 'Approved',
    title: 'Aprobadas',
    icon: createElement(CheckCircle2, { className: 'size-3.5 text-amber-500' }),
    backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.warning,
  },
  {
    type: 'PendingExecution',
    title: 'Pendientes de ejecución',
    icon: createElement(Clock, { className: 'size-3.5 text-slate-500' }),
    backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.default,
  },
  {
    type: 'Queued',
    title: 'En cola',
    icon: createElement(Clock, { className: 'size-3.5 text-slate-500' }),
    backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.default,
  },
  {
    type: 'Scheduled',
    title: 'Programadas',
    icon: createElement(CalendarClock, { className: 'size-3.5 text-indigo-500' }),
    backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.info,
  },
  {
    type: 'Running',
    title: 'En ejecución',
    icon: createElement(Zap, { className: 'size-3.5 text-blue-500' }),
    backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.info,
  },
  {
    type: 'Retry',
    title: 'En reintento',
    icon: createElement(Clock, { className: 'size-3.5 text-amber-500' }),
    backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.warning,
  },
  {
    type: 'Paused',
    title: 'En pausa',
    icon: createElement(Clock, { className: 'size-3.5 text-amber-500' }),
    backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.warning,
  },
  {
    type: 'Executed',
    title: 'Ejecutadas',
    icon: createElement(Activity, { className: 'size-3.5 text-blue-500' }),
    backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.info,
  },
  {
    type: 'VerificationPending',
    title: 'Pendientes de verificación',
    icon: createElement(ShieldAlert, { className: 'size-3.5 text-purple-500' }),
    backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.pendingVerification,
  },
  {
    type: 'Verified',
    title: 'Verificadas',
    icon: createElement(CheckCircle2, { className: 'size-3.5 text-emerald-500' }),
    backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.success,
  },
  {
    type: 'Completed',
    title: 'Finalizadas',
    icon: createElement(CheckCircle2, { className: 'size-3.5 text-emerald-500' }),
    backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.success,
  },
  {
    type: 'Closed',
    title: 'Cerradas',
    icon: createElement(LockKeyhole, { className: 'size-3.5 text-emerald-500' }),
    backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.success,
  },
  {
    type: 'Failed',
    title: 'Fallidas',
    icon: createElement(AlertCircle, { className: 'size-3.5 text-rose-500' }),
    backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.danger,
  },
  {
    type: 'Rejected',
    title: 'Rechazadas',
    icon: createElement(Ban, { className: 'size-3.5 text-rose-500' }),
    backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.danger,
  },
  {
    type: 'Cancelled',
    title: 'Canceladas',
    icon: createElement(XCircle, { className: 'size-3.5 text-slate-500' }),
    backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.default,
  },
  {
    type: 'Other',
    title: 'Otras',
    icon: createElement(Layers, { className: 'size-3.5 text-slate-400' }),
    backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.default,
  },
];

export function resolveRemediationStatusGroup(task: AccessRemediationTask): string {
  const status = resolveRemediationOperationalStatus(task);
  if (REMEDIATION_STATUS_GROUPS.some((g) => g.type === status)) {
    return status;
  }
  return 'Other';
}

export function resolveRemediationTypeGroup(task: AccessRemediationTask): string {
  return task.operationLabel || 'Operación gobernada';
}

export function resolveRemediationSeverityGroup(task: AccessRemediationTask): string {
  return task.severity || 'Normal';
}

export function resolveRemediationCampaignGroup(task: AccessRemediationTask): string {
  return task.campaignName || 'Sin campaña vinculada';
}

export function getRemediationRowGrouping(
  groupingMode: AccessRemediationGrouping,
  items: AccessRemediationTask[]
): DataTableRowGrouping<AccessRemediationTask> | undefined {
  if (groupingMode === 'none') {
    return undefined;
  }

  if (groupingMode === 'status') {
    return {
      getRowType: resolveRemediationStatusGroup,
      groups: REMEDIATION_STATUS_GROUPS,
    };
  }

  if (groupingMode === 'type') {
    const uniqueTypes = Array.from(new Set(items.map(resolveRemediationTypeGroup))).sort();
    return {
      getRowType: resolveRemediationTypeGroup,
      groups: uniqueTypes.map((type) => ({
        type,
        title: type,
      })),
    };
  }

  if (groupingMode === 'severity') {
    const uniqueSeverities = Array.from(new Set(items.map(resolveRemediationSeverityGroup))).sort();
    return {
      getRowType: resolveRemediationSeverityGroup,
      groups: uniqueSeverities.map((sev) => ({
        type: sev,
        title: `Criticidad: ${sev}`,
      })),
    };
  }

  if (groupingMode === 'campaign') {
    const uniqueCampaigns = Array.from(new Set(items.map(resolveRemediationCampaignGroup))).sort();
    return {
      getRowType: resolveRemediationCampaignGroup,
      groups: uniqueCampaigns.map((camp) => ({
        type: camp,
        title: camp,
      })),
    };
  }

  return undefined;
}
