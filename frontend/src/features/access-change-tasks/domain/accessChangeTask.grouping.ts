import { createElement } from 'react';
import {
  AlertCircle,
  Ban,
  CalendarClock,
  CheckCircle2,
  Clock,
  Layers,
  RotateCcw,
  ShieldAlert,
  Undo2,
  Zap,
} from 'lucide-react';
import {
  DATA_TABLE_GROUP_BACKGROUNDS,
  type DataTableRowGrouping,
  type DataTableGroupDefinition,
} from '@/shared/ui/DataTable';
import type { AccessChangeTask, AccessChangeTaskGrouping } from './accessChangeTask.types';
import { resolveModelChangeLifecycleStatus } from './accessChangeTask.presentation';

export const MODEL_CHANGE_GROUPING_OPTIONS = [
  { label: 'Estado', value: 'status' },
  { label: 'Tipo de cambio', value: 'changeType' },
  { label: 'Entidad', value: 'entity' },
  { label: 'Ninguna', value: 'none' },
];

export const MODEL_CHANGE_STATUS_GROUPS: DataTableGroupDefinition[] = [
  {
    type: 'PendingApproval',
    title: 'Pendientes de aprobación',
    icon: createElement(ShieldAlert, { className: 'size-3.5 text-slate-500' }),
    backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.default,
  },
  {
    type: 'PendingExecution',
    title: 'Pendientes de ejecución',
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
    type: 'Queued',
    title: 'En cola',
    icon: createElement(Clock, { className: 'size-3.5 text-amber-500' }),
    backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.warning,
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
    icon: createElement(RotateCcw, { className: 'size-3.5 text-slate-500' }),
    backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.default,
  },
  {
    type: 'Completed',
    title: 'Completadas',
    icon: createElement(CheckCircle2, { className: 'size-3.5 text-emerald-500' }),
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
    title: 'Revertidas / Prorrogadas',
    icon: createElement(Undo2, { className: 'size-3.5 text-slate-500' }),
    backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.default,
  },
  {
    type: 'Other',
    title: 'Otras',
    icon: createElement(Layers, { className: 'size-3.5 text-slate-400' }),
    backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.default,
  },
];

export function resolveModelChangeStatusGroup(task: AccessChangeTask): string {
  return resolveModelChangeLifecycleStatus(task);
}

export function resolveModelChangeTypeGroup(task: AccessChangeTask): string {
  return task.operationTranslated || 'Cambio de modelo';
}

export function resolveModelChangeEntityGroup(task: AccessChangeTask): string {
  return task.displayEntity || 'General';
}

export function getModelChangeRowGrouping(
  groupingMode: AccessChangeTaskGrouping,
  items: AccessChangeTask[]
): DataTableRowGrouping<AccessChangeTask> | undefined {
  if (groupingMode === 'none') {
    return undefined;
  }

  if (groupingMode === 'status') {
    return {
      getRowType: resolveModelChangeStatusGroup,
      groups: MODEL_CHANGE_STATUS_GROUPS,
    };
  }

  if (groupingMode === 'changeType') {
    const uniqueTypes = Array.from(new Set(items.map(resolveModelChangeTypeGroup))).sort();
    return {
      getRowType: resolveModelChangeTypeGroup,
      groups: uniqueTypes.map((type) => ({
        type,
        title: type,
      })),
    };
  }

  if (groupingMode === 'entity') {
    const uniqueEntities = Array.from(new Set(items.map(resolveModelChangeEntityGroup))).sort();
    return {
      getRowType: resolveModelChangeEntityGroup,
      groups: uniqueEntities.map((entity) => ({
        type: entity,
        title: entity,
      })),
    };
  }

  return undefined;
}
