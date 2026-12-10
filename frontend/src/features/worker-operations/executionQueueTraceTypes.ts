import type { PagedResult } from '@/services/api';
import type { EntityId } from '@/shared/entityId';
import type { ExecutionQueueResourceReference } from './workerOperationsTypes';
import type { ExecutionQueueActionCapabilities } from './api/workerOperations.dto';

export type ExecutionQueueTraceSection = 'tasks' | 'jobs' | 'origins';
export type ExecutionQueueTraceItem = {
  id: EntityId;
  kind: 'task' | 'job' | 'origin';
  label: string;
  type: string;
  status: string;
  isHistoricalFailure?: boolean;
  actionCapabilities?: ExecutionQueueActionCapabilities | null;
  relationship: string;
  personReference?: ExecutionQueueResourceReference | null;
  createdAt?: string | null;
  startedAt?: string | null;
  finishedAt?: string | null;
  executedAt?: string | null;
};
export type ExecutionQueueTracePage = {
  queueItemId: EntityId;
  parentQueueItemId: EntityId | null;
  queueStatus: string;
  section: ExecutionQueueTraceSection;
  availableStatuses?: string[];
  summary: {
    hasRecordedAssociations: boolean;
    persons: number;
    taskCount: number;
    jobCount: number;
    originCount: number;
    accessTaskStatuses: Record<string, number>;
    identityTaskStatuses: Record<string, number>;
    otherTaskStatuses: Record<string, number>;
    jobStatuses: Record<string, number>;
  };
  relations: PagedResult<ExecutionQueueTraceItem>;
};
