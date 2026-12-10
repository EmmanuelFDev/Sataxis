import type {
  DataTableGroupDefinition,
  DataTableGroupingOption,
} from '@/shared/ui/DataTable';
import { DATA_TABLE_GROUP_BACKGROUNDS } from '@/shared/ui/DataTable';
import {
  AlertCircle,
  AlertTriangle,
  Ban,
  CalendarClock,
  CheckCircle2,
  CirclePause,
  Clock,
  Info,
  Layers,
  RotateCcw,
  Terminal,
  XCircle,
  Zap,
} from 'lucide-react';
import type { WorkerLogRow } from '../domain/workerLog.types';

export type WorkerLogGroupingMode = 'none' | 'status' | 'level';

export const WORKER_LOG_GROUPING_OPTIONS = [
  {
    value: 'none',
    label: 'Sin grupo',
    description: 'Muestra una única lista sin separadores.',
  },
  {
    value: 'status',
    label: 'Estado',
    description: 'Separa los eventos por el estado del trabajo.',
  },
  {
    value: 'level',
    label: 'Tipo de registro',
    description: 'Separa los eventos por su clasificación técnica.',
  },
] satisfies readonly DataTableGroupingOption<WorkerLogGroupingMode>[];

export const WORKER_LOG_STATUS_GROUPS = [
  { type: 'Running', title: 'En ejecución', icon: <Zap className="size-3.5 text-blue-500" />, backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.info },
  { type: 'Queued', title: 'En cola', icon: <Clock className="size-3.5 text-slate-500" /> },
  { type: 'Scheduled', title: 'Programado', icon: <CalendarClock className="size-3.5 text-indigo-500" />, backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.info },
  { type: 'Retry', title: 'Reintento programado', icon: <RotateCcw className="size-3.5 text-amber-500" />, backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.warning },
  { type: 'Paused', title: 'Pausado', icon: <CirclePause className="size-3.5 text-amber-500" />, backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.warning },
  { type: 'Completed', title: 'Finalizado', icon: <CheckCircle2 className="size-3.5 text-emerald-500" />, backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.success },
  { type: 'Failed', title: 'Error', icon: <AlertCircle className="size-3.5 text-rose-500" />, backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.danger },
  { type: 'Cancelled', title: 'Cancelado', icon: <XCircle className="size-3.5 text-slate-400" /> },
  { type: 'Rejected', title: 'Rechazado', icon: <Ban className="size-3.5 text-rose-500" />, backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.danger },
  { type: 'Other', title: 'Otros estados', icon: <Layers className="size-3.5 text-slate-400" /> },
] satisfies readonly DataTableGroupDefinition<string>[];

export const WORKER_LOG_LEVEL_GROUPS = [
  { type: 'Error', title: 'Errores', icon: <AlertCircle className="size-3.5 text-rose-500" />, backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.danger },
  { type: 'Warning', title: 'Advertencias', icon: <AlertTriangle className="size-3.5 text-amber-500" />, backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.warning },
  { type: 'Information', title: 'Información', icon: <Info className="size-3.5 text-blue-500" />, backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.info },
  { type: 'Debug', title: 'Diagnóstico técnico', icon: <Terminal className="size-3.5 text-slate-500" /> },
  { type: 'Other', title: 'Otras clasificaciones', icon: <Layers className="size-3.5 text-slate-400" /> },
] satisfies readonly DataTableGroupDefinition<string>[];

function resolveKnownGroup(value: string | null | undefined, groups: readonly DataTableGroupDefinition<string>[]): string {
  const normalized = (value || '').trim();
  return groups.find((group) => group.type.toLowerCase() === normalized.toLowerCase())?.type ?? 'Other';
}

export function resolveWorkerLogStatus(log: WorkerLogRow): string {
  return resolveKnownGroup(log.status, WORKER_LOG_STATUS_GROUPS);
}

export function resolveWorkerLogLevel(log: WorkerLogRow): string {
  return resolveKnownGroup(log.level, WORKER_LOG_LEVEL_GROUPS);
}
