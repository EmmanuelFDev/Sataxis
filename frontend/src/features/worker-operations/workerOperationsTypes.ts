import type { EntityId } from '@/shared/entityId';

export type ExecutionQueueResourceReference = {
  entityType: string;
  entityId: EntityId;
  displayName: string;
  secondaryText: string;
};

export type ExecutionQueueBlockerReference = {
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
};

export type ExecutionQueueChildSummary = {
  total: number;
  pending: number;
  running: number;
  paused: number;
  completed: number;
  failed: number;
  rejected: number;
  cancelled: number;
  firstUnfinishedChildPublicId?: EntityId | null;
  firstFailedChildPublicId?: EntityId | null;
};

export type ExecutionQueueOverallSummary = {
  status: string;
  isTerminal: boolean;
  progressPercent: number;
  progressCurrent: number;
  progressTotal: number;
  progressMessage: string;
};

export type ExecutionQueueItem = {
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
  waitingResourceReference?: ExecutionQueueResourceReference | null;
  blockingChain?: ExecutionQueueBlockerReference[];
  blockingChainWarning?: string;
  childSummary?: ExecutionQueueChildSummary | null;
  overallSummary?: ExecutionQueueOverallSummary | null;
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
};

export type ExecutionQueueItemLog = {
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
};

export type ExecutionQueueProgressUpdate = {
  queueItemId: EntityId;
  occurredAt: string;
  status: string;
  progressPercent: number;
  progressCurrent: number;
  progressTotal: number;
  progressMessage: string;
};

export type WorkerQueueSetting = {
  queueName: string;
  enabled: boolean;
  maxConcurrency: number;
  priorityWeight: number;
  maxAttempts: number;
  retryDelaySeconds: number;
  timeoutMinutes: number;
};

export type WorkerSettings = {
  rowVersion?: string;
  threads: number;
  pollIntervalSeconds: number;
  lockMinutes: number;
  paused: boolean;
  logLevel: string;
  configVersion: number;
  queues: WorkerQueueSetting[];
};

export type WorkerNode = {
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
};

export type WorkerControlCommand = {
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
};

export type StatusCount = { status: string; count: number };
export type QueueCount = { queueName: string; status: string; count: number };

export type QueueMetrics = {
  utc: string;
  settings: WorkerSettings | null;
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
  byStatus: StatusCount[];
  byQueue: QueueCount[];
  runningItems: ExecutionQueueItem[];
  pendingItems: ExecutionQueueItem[];
  lastLogs: ExecutionQueueItemLog[];
  workersOnline: number;
  workers: WorkerNode[];
};

export type QueueAction = 'retry' | 'pause' | 'resume' | 'cancel' | 'observe';
export type WorkerGlobalAction = 'pause' | 'resume' | 'reload' | 'restart-service';
