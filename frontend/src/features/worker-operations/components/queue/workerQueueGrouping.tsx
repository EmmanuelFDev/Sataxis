import type {
  DataTableGroupDefinition,
  DataTableGroupingOption,
} from '@/shared/ui/DataTable';
import { DATA_TABLE_GROUP_BACKGROUNDS } from '@/shared/ui/DataTable';
import {
  Activity,
  AlertCircle,
  Ban,
  CalendarClock,
  CheckCircle2,
  CirclePause,
  Clock,
  Layers,
  RotateCcw,
  Server,
  ShieldAlert,
  XCircle,
  Zap,
} from 'lucide-react';
import type { WorkerQueueItem } from '../../domain/workerOperation.types';

export type WorkerQueueGroupingMode = 'none' | 'status' | 'queue' | 'priority';

export const WORKER_QUEUE_GROUPING_OPTIONS = [
  {
    value: 'none',
    label: 'Sin grupo',
    description: 'Muestra una única lista sin separadores.',
  },
  {
    value: 'status',
    label: 'Estado',
    description: 'Separa los trabajos por su estado de ejecución.',
  },
  {
    value: 'queue',
    label: 'Cola',
    description: 'Separa los trabajos por su cola de procesamiento.',
  },
  {
    value: 'priority',
    label: 'Prioridad',
    description: 'Separa los trabajos por su nivel de prioridad.',
  },
] satisfies readonly DataTableGroupingOption<WorkerQueueGroupingMode>[];

export const WORKER_QUEUE_STATUS_GROUPS = [
  {
    type: 'Running',
    title: 'En ejecución',
    icon: <Zap className="size-3.5 text-blue-500" />,
    backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.info,
  },
  {
    type: 'Queued',
    title: 'En cola',
    icon: <Clock className="size-3.5 text-slate-500" />,
  },
  {
    type: 'Scheduled',
    title: 'Programado',
    icon: <CalendarClock className="size-3.5 text-indigo-500" />,
    backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.info,
  },
  {
    type: 'Retry',
    title: 'Reintento programado',
    icon: <RotateCcw className="size-3.5 text-amber-500" />,
    backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.warning,
  },
  {
    type: 'Paused',
    title: 'Pausado',
    icon: <CirclePause className="size-3.5 text-amber-500" />,
    backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.warning,
  },
  {
    type: 'Completed',
    title: 'Completado',
    backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.success,
    icon: <CheckCircle2 className="size-3.5 text-emerald-500" />,
  },
  {
    type: 'Failed',
    title: 'Fallido',
    icon: <AlertCircle className="size-3.5 text-rose-500" />,
    backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.danger,
  },
  {
    type: 'Cancelled',
    title: 'Cancelado',
    icon: <XCircle className="size-3.5 text-slate-400" />,
  },
  {
    type: 'Rejected',
    title: 'Rechazado',
    icon: <Ban className="size-3.5 text-rose-500" />,
    backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.danger,
  },
  {
    type: 'Other',
    title: 'Otros estados',
    icon: <Layers className="size-3.5 text-slate-400" />,
  },
] satisfies readonly DataTableGroupDefinition<string>[];

export const WORKER_QUEUE_QUEUE_GROUPS = [
  {
    type: 'certification',
    title: 'Certificaciones',
    icon: <ShieldAlert className="size-3.5 text-rose-500" />,
  },
  {
    type: 'iam-access',
    title: 'Asignación de accesos',
    icon: <Activity className="size-3.5 text-amber-500" />,
  },
  {
    type: 'imports',
    title: 'Importaciones',
    icon: <Server className="size-3.5 text-blue-500" />,
  },
  {
    type: 'platform-remediation',
    title: 'Remediaciones',
    icon: <Server className="size-3.5 text-slate-500" />,
  },
  {
    type: 'reports',
    title: 'Reportes',
    icon: <Layers className="size-3.5 text-indigo-500" />,
  },
  {
    type: 'notifications',
    title: 'Notificaciones',
    icon: <Activity className="size-3.5 text-blue-500" />,
  },
  {
    type: 'scheduled',
    title: 'Procesos programados',
    icon: <Clock className="size-3.5 text-purple-500" />,
  },
  {
    type: 'default',
    title: 'General',
    icon: <Server className="size-3.5 text-slate-400" />,
  },
  {
    type: 'Other',
    title: 'Otras colas',
    icon: <Server className="size-3.5 text-slate-400" />,
  },
] satisfies readonly DataTableGroupDefinition<string>[];

export const WORKER_QUEUE_PRIORITY_GROUPS = [
  {
    type: 'Critical',
    title: 'Crítica',
    icon: <ShieldAlert className="size-3.5 text-rose-500" />,
    backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.danger,
  },
  {
    type: 'High',
    title: 'Alta',
    icon: <Activity className="size-3.5 text-amber-500" />,
  },
  {
    type: 'Normal',
    title: 'Normal',
    icon: <Clock className="size-3.5 text-blue-500" />,
  },
  {
    type: 'Low',
    title: 'Baja',
    icon: <Clock className="size-3.5 text-slate-400" />,
  },
  {
    type: 'Other',
    title: 'Otras prioridades',
    icon: <Clock className="size-3.5 text-slate-400" />,
  },
] satisfies readonly DataTableGroupDefinition<string>[];

export function resolveWorkerQueueStatus(item: WorkerQueueItem): string {
  const status = (item.status || '').trim();
  const matched = WORKER_QUEUE_STATUS_GROUPS.find(
    (g) => g.type.toLowerCase() === status.toLowerCase()
  );
  return matched?.type ?? 'Other';
}

export function resolveWorkerQueueName(item: WorkerQueueItem): string {
  const queue = (item.queueName || 'default').toLowerCase();
  const known = WORKER_QUEUE_QUEUE_GROUPS.some((g) => g.type === queue);
  return known ? queue : 'Other';
}

export function resolveWorkerQueuePriority(item: WorkerQueueItem): string {
  const priority = item.priority || 'Normal';
  const known = WORKER_QUEUE_PRIORITY_GROUPS.some((g) => g.type.toLowerCase() === priority.toLowerCase());
  if (known) {
    const matched = WORKER_QUEUE_PRIORITY_GROUPS.find((g) => g.type.toLowerCase() === priority.toLowerCase());
    return matched?.type ?? 'Other';
  }
  return 'Other';
}
