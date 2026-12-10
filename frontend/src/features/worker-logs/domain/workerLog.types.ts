import type { ExecutionQueueItemLogDto } from '@/features/worker-operations/api/workerOperations.dto';

export interface WorkerLogRow extends ExecutionQueueItemLogDto {
  id: string;
}

export interface WorkerLogFilters {
  search: string;
  level: string;
  queueName: string;
}

export interface WorkerLogPageCounters {
  error: number;
  warning: number;
  information: number;
}

export interface WorkerLogTimelineValues {
  error: number;
  warning: number;
  information: number;
  debug: number;
  other: number;
}

export interface WorkerLogTimelineEntry {
  level: keyof WorkerLogTimelineValues;
  message: string;
  queueName?: string;
  status?: string;
  workerName?: string;
  executionQueueItemId?: string | null;
}

export interface WorkerLogTimelineBucket {
  timestamp: number;
  values: WorkerLogTimelineValues;
  total: number;
  entries?: WorkerLogTimelineEntry[];
}

export interface WorkerLogTimelineSnapshot {
  total: number;
  buckets: WorkerLogTimelineBucket[];
}
