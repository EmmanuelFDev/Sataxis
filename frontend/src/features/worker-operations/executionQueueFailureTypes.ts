import type { PagedResult } from '@/services/api';
import type { EntityId } from '@/shared/entityId';
import type {
  ExecutionQueueActionCapabilities,
  ExecutionQueueResourceReferenceDto,
} from './api/workerOperations.dto';

export interface ExecutionQueueFailureCause {
  message: string;
  count: number;
}

export interface ExecutionQueueFailureItem {
  id: EntityId;
  label: string;
  type: string;
  status: string;
  relationship: string;
  message: string;
  correlationId: string;
  attempts: number;
  maxAttempts: number;
  finishedAt: string | null;
  isHistoricalAttempt: boolean;
  isAdministrativelyClosed: boolean;
  taskReference: string;
  personReference: ExecutionQueueResourceReferenceDto | null;
  actionCapabilities: ExecutionQueueActionCapabilities | null;
}

export interface ExecutionQueueFailurePage {
  queueItemId: EntityId;
  affectedCount: number;
  currentFailureCount: number;
  historicalFailureCount: number;
  closedFailureCount: number;
  retryableCount: number;
  causes: ExecutionQueueFailureCause[];
  items: PagedResult<ExecutionQueueFailureItem>;
}
