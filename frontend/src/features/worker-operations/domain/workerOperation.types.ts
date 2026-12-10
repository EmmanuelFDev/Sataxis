import type { ChangeReviewContext } from '@/shared/governed-operations/changeReview';
import type { EntityId } from '@/shared/entityId';
import type { AccessSynchronizationPrerequisite } from '@/shared/governed-operations/accessSynchronizationPrerequisite';
import type {
  ExecutionQueueBlockerReferenceDto,
  ExecutionQueueTaskReferenceDto,
  ExecutionQueueActionCapabilities,
  OperationalRecoveryInfo,
  AdministrativeClosureInfo,
  ExternalOutcomeRecoveryInfo,
  ExecutionQueueChildSummaryDto,
  ExecutionQueueItemLogDto,
  ExecutionQueueOverallSummaryDto,
  ExecutionQueueResourceReferenceDto,
  QueueAction,
  QueueMetricsDto,
  WorkerGlobalAction,
  WorkerNodeDto,
  WorkerSettingsDto,
} from '../api/workerOperations.dto';

export type WorkerJobStatus =
  | 'Queued'
  | 'Scheduled'
  | 'Running'
  | 'Paused'
  | 'Retry'
  | 'Completed'
  | 'Failed'
  | 'Cancelled'
  | 'Rejected'
  | (string & {});

export interface WorkerJobItem {
  synchronizationPrerequisites?: AccessSynchronizationPrerequisite[];
  operationalTask?: ExecutionQueueTaskReferenceDto | null;
  predecessorOperationalTask?: ExecutionQueueTaskReferenceDto | null;
  blockingOperationalTask?: ExecutionQueueTaskReferenceDto | null;
  operationLabel?: string | null;
  rowVersion?: string;
  administrativeClosure?: AdministrativeClosureInfo | null;
  administrativeClosureScopeVersion?: string;
  operationalRecovery?: OperationalRecoveryInfo | null;
  externalOutcomeRecovery?: ExternalOutcomeRecoveryInfo | null;
  actionCapabilities?: ExecutionQueueActionCapabilities | null;
  changeContext?: ChangeReviewContext | null;
  id: EntityId;
  queueName: string;
  jobType: string;
  operationType: string;
  operationVersion: number;
  status: WorkerJobStatus;
  priority: string;
  priorityWeight: number;
  payloadJson: string;
  requestSource: string;
  entityType: string;
  entitySequence?: number | null;
  correlationId: string;
  availableAt: string;
  startedAt?: string | null;
  finishedAt?: string | null;
  lockedUntil?: string | null;
  lockedByWorkerName: string;
  attempts: number;
  maxAttempts: number;
  lastHeartbeatAt?: string | null;
  progressPercent: number;
  progressCurrent: number;
  progressTotal: number;
  progressMessage: string;
  waitingForExecutionQueueItemPublicId?: EntityId | null;
  predecessorExecutionQueueItemPublicId?: EntityId | null;
  waitingResourceReference?: ExecutionQueueResourceReferenceDto | null;
  blockingChain?: ExecutionQueueBlockerReferenceDto[];
  blockingChainWarning?: string;
  childSummary?: ExecutionQueueChildSummaryDto | null;
  overallSummary?: ExecutionQueueOverallSummaryDto | null;
  directDependentCount?: number;
  waitingForResource: string;
  waitingReasonCode: string;
  lastProgressAt?: string | null;
  pauseRequested: boolean;
  pausedAt?: string | null;
  pauseReason: string;
  cancelRequested: boolean;
  cancelRequestedAt?: string | null;
  cancelReason: string;
  resultJson: string;
  errorMessage: string;
  retryBlockReason?: string | null;
  cancelBlockReason?: string | null;
  observeBlockReason?: string | null;
  pauseBlockReason?: string | null;
}

export type WorkerJobLog = ExecutionQueueItemLogDto;
export type WorkerNode = WorkerNodeDto;
export type WorkerSettings = WorkerSettingsDto;

export type WorkerQueueItem = WorkerJobItem;
export type WorkerOperationLog = ExecutionQueueItemLogDto;
export type WorkerQueueMetrics = QueueMetricsDto;
export type { WorkerExecutiveKpis } from './workerOperationMetrics';

export interface WorkerOperationCapabilities {
  canPause: boolean;
  canResume: boolean;
  canRetry: boolean;
  canCancel: boolean;
  canObserve: boolean;
  isPaused: boolean;
  isLegacyExternalPause: boolean;
  isGovernedCampaign: boolean;
  pauseBlockReason?: string | null;
  retryBlockReason?: string | null;
  cancelBlockReason?: string | null;
  observeBlockReason?: string | null;
}

export interface WorkerQueueFiltersState {
  search: string;
  status: string;
  queueName: string;
}

export type { QueueAction, WorkerGlobalAction };
