import type { ChangeReviewContext } from '@/shared/governed-operations/changeReview';
import type { EntityId } from '@/shared/entityId';
import type { AccessSynchronizationPrerequisite } from '@/shared/governed-operations/accessSynchronizationPrerequisite';
import type { OperationActionCapability } from '@/shared/governed-operations/operationActionCapability';

export interface ExecutionQueueActionCapabilities {
  canPause: OperationActionCapability;
  canResume: OperationActionCapability;
  canRetry: OperationActionCapability;
  canCancel: OperationActionCapability;
  canObserve: OperationActionCapability;
  canCloseAdministrative?: OperationActionCapability;
  canRecoverOperability?: OperationActionCapability;
  canResolveExternalOutcome?: OperationActionCapability;
}

export interface PagedResultDto<T> {
  items: T[];
  total: number;
  page?: number;
  pageSize?: number;
}

export interface ExecutionQueueResourceReferenceDto {
  entityType: string;
  entityId: EntityId;
  displayName: string;
  secondaryText: string;
}

export interface ExecutionQueueBlockerReferenceDto {
  operationalTask?: ExecutionQueueTaskReferenceDto | null;
  id: EntityId;
  jobType: string;
  operationType: string;
  status: string;
  entitySequence?: number | null;
  depth: number;
  isRootCause: boolean;
  isActionableAccessChangeTask: boolean;
  directDependentCount: number;
  cancellationImpact: string;
}

export interface ExecutionQueueTaskReferenceDto {
  id: EntityId;
  kind: 'ModelChange' | 'AccessRemediation';
  isOrigin: boolean;
}

export interface ExecutionQueueChildSummaryDto {
  total: number;
  pending: number;
  running: number;
  paused: number;
  completed: number;
  failed: number;
  failedRequiringAttention?: number;
  historicalFailed?: number;
  rejected: number;
  cancelled: number;
  firstUnfinishedChildPublicId?: EntityId | null;
  firstFailedChildPublicId?: EntityId | null;
}

export interface ExecutionQueueOverallSummaryDto {
  status: string;
  isTerminal: boolean;
  progressPercent: number;
  progressCurrent: number;
  progressTotal: number;
  progressMessage: string;
}

export interface ExecutionQueueItemDto {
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
  status: string;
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
}

export interface OperationalRecoveryInfo {
  version: number;
  executionQueueItemId: string;
  recoveredBySysUserId: string;
  recoveredAt: string;
  reason: string;
  previousStatus: string;
  incidentsRemainOpen: boolean;
}

export interface RecoverOperabilityRequest {
  rowVersion: string;
  reason: string;
  acknowledgeOpenIncidents: boolean;
  closeFollowUp?: boolean;
  scopeVersion?: string;
}

export interface ExecutionQueueItemLogDto {
  executionQueueItemId?: EntityId | null;
  timestamp: string;
  level: string;
  message: string;
  detailsJson: string;
  queueName?: string;
  jobType?: string;
  status?: string;
  lockedByWorkerName?: string;
  correlationId?: string;
}

export interface WorkerQueueSettingDto {
  queueName: string;
  enabled: boolean;
  maxConcurrency: number;
  priorityWeight: number;
  maxAttempts: number;
  retryDelaySeconds: number;
  timeoutMinutes: number;
}

export interface WorkerSettingsDto {
  rowVersion?: string;
  threads: number;
  pollIntervalSeconds: number;
  lockMinutes: number;
  paused: boolean;
  logLevel: string;
  configVersion: number;
  queues: WorkerQueueSettingDto[];
}

export interface WorkerNodeDto {
  workerName: string;
  machineName: string;
  serviceVersion: string;
  status: string;
  configuredThreads: number;
  activeThreads: number;
  configVersion: number;
  lastHeartbeatAt: string;
  startedAt: string;
  detailsJson: string;
}

export interface WorkerControlCommandDto {
  commandType: string;
  status: string;
  requestedBySysUserId?: EntityId | null;
  requestedBySysUserPublicId?: EntityId | null;
  requestedAt: string;
  acknowledgedAt?: string | null;
  completedAt?: string | null;
  targetWorkerName: string;
  reason: string;
  resultMessage: string;
  errorMessage: string;
  detailsJson: string;
}

export interface StatusCountDto {
  status: string;
  count: number;
}

export interface QueueCountDto {
  queueName: string;
  status: string;
  count: number;
}

export interface QueueMetricsDto {
  utc: string;
  settings: WorkerSettingsDto | null;
  processingPaused?: boolean | null;
  disabledQueues?: string[] | null;
  total: number;
  pending: number;
  running: number;
  completedToday: number;
  failedToday: number;
  cancelledToday: number;
  retry: number;
  paused: number;
  averageDurationSeconds: number;
  byStatus: StatusCountDto[];
  byQueue: QueueCountDto[];
  runningItems: ExecutionQueueItemDto[];
  pendingItems: ExecutionQueueItemDto[];
  lastLogs: ExecutionQueueItemLogDto[];
  workersOnline: number;
  workers: WorkerNodeDto[];
}

export type QueueAction = 'retry' | 'pause' | 'resume' | 'cancel' | 'observe';

export interface ExecutionQueueBulkActionResultDto {
  affectedCount: number;
  items: ExecutionQueueItemDto[];
}
export type WorkerGlobalAction = 'pause' | 'resume' | 'reload' | 'restart-service';

export interface ResolveExternalOutcomeRequest {
  rowVersion: string;
  reason: string;
  evidenceReference: string;
  remoteExecutionFinished: boolean;
}

export interface ExternalOutcomeRecoveryInfo {
  version: number;
  originalExecutionQueueItemId: string;
  observationExecutionQueueItemId: string;
  reviewedBySysUserId: string;
  reviewedAt: string;
  targetFingerprint: string;
  observedPresent: boolean;
  reason: string;
  evidenceReference: string;
}

export interface ExecutionQueueRetryTarget {
  id: string;
  rowVersion: string;
}

export interface ExecutionQueueRetryPlan {
  rootId: string;
  rootRowVersion: string;
  failedCount: number;
  blockedCount: number;
  targets: ExecutionQueueRetryTarget[];
  blockReasons: string[];
}

export interface RetryExecutionQueueDescendantsRequest {
  rootRowVersion: string;
  targets: ExecutionQueueRetryTarget[];
  reason: string;
}

export interface ExecutionQueueRetryResult {
  accepted: number;
  skipped: number;
  messages: string[];
}

export interface AdministrativeClosureInfo {
  version: number; executionQueueItemId: string; closedBySysUserId: string;
  closedAt: string; reason: string; scopeVersion: string; failedJobs: number;
}
export interface CloseAdministrativeRequest {
  rowVersion: string; scopeVersion: string; reason: string; acknowledgeUnchangedOutcome: boolean;
}
