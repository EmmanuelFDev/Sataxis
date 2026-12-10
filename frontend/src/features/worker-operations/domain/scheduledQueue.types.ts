import type { EntityId } from '@/shared/entityId';
import type { GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';
import type { ScheduleType, ScheduledJobStatus } from './scheduledJob.types';

export type QueueState =
  | 'Cola pausada'
  | 'Listo para ejecutar'
  | 'En espera'
  | 'En ejecución'
  | 'Pausado'
  | 'Deshabilitado';

export type QueueItemStatus =
  | ScheduledJobStatus
  | 'Queued'
  | 'Running'
  | 'Scheduled'
  | 'Paused'
  | 'Retry'
  | 'Completed'
  | 'Failed'
  | 'Cancelled';

export interface ScheduledQueueItem {
  canConfigureReport?: boolean;
  id: EntityId;
  name: string;
  module: string;
  scheduleType: ScheduleType | 'Programada';
  isEnabled: boolean;
  nextRunAt: string | null;
  lastRunAt: string | null;
  lastResultMessage: string;
  status: QueueItemStatus;
  queueState: QueueState;
  canCancel: boolean;
  canPause: boolean;
  canRunNow: boolean;
  source: 'ScheduledJob' | 'ExecutionQueue';
  deletionPending: boolean;
  governedOperations: GovernedOperationSummary[];
}

export interface ScheduledRunningItem {
  id: EntityId;
  scheduledJobId: EntityId | null;
  startedAt: string | null;
  status: string;
  resultMessage: string;
  detailsJson: string;
  source: 'ScheduledJob' | 'ExecutionQueue';
}

export interface ScheduledQueueOverview {
  total: number;
  page: number;
  pageSize: number;
  items: ScheduledQueueItem[];
  paused: boolean;
  message?: string;
}

export interface ScheduledQueueQuery {
  page: number;
  pageSize: number;
  search?: string;
  filter?: 'all' | 'waiting' | 'running' | 'paused' | 'disabled' | 'completed';
  sortBy?: string;
  sortDir?: 'asc' | 'desc';
  itemId?: EntityId;
  source?: ScheduledQueueItem['source'];
}
