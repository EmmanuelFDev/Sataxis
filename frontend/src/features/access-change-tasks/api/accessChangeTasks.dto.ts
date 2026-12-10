import type { ApprovalCycleHistory } from '@/shared/governed-operations/approvalFlow';
import type { ModelChangeApplication } from '../domain/accessChangeTask.types';
import type { ChangeReviewContext } from '@/shared/governed-operations/changeReview';
import type { GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';
import type { NotificationResourceLink } from '@/features/notifications/notificationTypes';
import type { EntityId } from '@/shared/entityId';
import type { OperationReasonMode } from '@/features/access-approval-policy/domain/accessApprovalPolicyTypes';
import type { ExecutionQueueChildSummaryDto, ExecutionQueueTaskReferenceDto } from '@/features/worker-operations/api/workerOperations.dto';

export interface AccessChangeSnapshotDto {
  status?: string;
  Status?: string;
  beforeJson?: string;
  BeforeJson?: string;
  afterJson?: string;
  AfterJson?: string;
  effectiveJson?: string;
  EffectiveJson?: string;
  reversalJson?: string;
  ReversalJson?: string;
  createdAt?: string;
  CreatedAt?: string;
  appliedAt?: string | null;
  AppliedAt?: string | null;
  revertedAt?: string | null;
  RevertedAt?: string | null;
  baseSnapshotHash?: string;
  BaseSnapshotHash?: string;
  effectiveSnapshotHash?: string;
  EffectiveSnapshotHash?: string;
  revision?: number;
  Revision?: number;
  rebasedFromExecutionQueueItemId?: EntityId | null;
  RebasedFromExecutionQueueItemId?: EntityId | null;
}

export interface WorkerDispatchDecisionDto {
  group?: string;
  Group?: string;
  mode?: string;
  Mode?: string;
  status?: string;
  Status?: string;
  blockReason?: string;
  BlockReason?: string;
  policy?: string;
  Policy?: string;
  approvalCount?: number;
  ApprovalCount?: number;
  requiredApprovalCount?: number;
  RequiredApprovalCount?: number;
  decidedAt?: string | null;
  DecidedAt?: string | null;
  canRetry?: boolean;
  CanRetry?: boolean;
}

export interface AccessChangeTaskDecisionCapabilityDto {
  canExtendExpiration?: boolean;
  extendExpirationBlockReason?: string;
  extendExpirationReasonMode?: OperationReasonMode | null;
  canAcknowledgeExpiration?: boolean;
  acknowledgeExpirationBlockReason?: string;
  canApprove?: boolean;
  CanApprove?: boolean;
  canReject?: boolean;
  CanReject?: boolean;
  blockReason?: string;
  BlockReason?: string;
  canSchedule?: boolean;
  CanSchedule?: boolean;
  scheduleBlockReason?: string;
  ScheduleBlockReason?: string;
  canApply?: boolean;
  CanApply?: boolean;
  applyBlockReason?: string;
  ApplyBlockReason?: string;
  canRevert?: boolean;
  CanRevert?: boolean;
  revertBlockReason?: string;
  RevertBlockReason?: string;
  canRetryDispatch?: boolean;
  CanRetryDispatch?: boolean;
  retryDispatchBlockReason?: string;
  RetryDispatchBlockReason?: string;
}

export interface ExecutionQueueResourceReferenceDto {
  entityType?: string;
  EntityType?: string;
  entityId?: EntityId;
  EntityId?: EntityId;
  displayName?: string;
  DisplayName?: string;
  secondaryText?: string;
  SecondaryText?: string;
}

export interface AccessChangeTaskDto extends ModelChangeApplication {
  pendingOperations?: GovernedOperationSummary[];
  resources?: NotificationResourceLink[];
  changeContext?: ChangeReviewContext | null;
  approvalRequirements?: import('../domain/accessChangeTask.types').ModelChangeApprovalRequirement[];
  previousApprovalCycles?: ApprovalCycleHistory[];
  operationLabel?: string;
  displayTitle?: string;
  DisplayTitle?: string;
  actionLabel?: string | null;
  OperationLabel?: string;
  id?: EntityId;
  Id?: EntityId;
  jobType?: string;
  JobType?: string;
  operationType?: string;
  OperationType?: string;
  status?: string;
  Status?: string;
  entityType?: string;
  EntityType?: string;
  entitySequence?: number | null;
  EntitySequence?: number | null;
  predecessorExecutionQueueItemId?: EntityId | null;
  PredecessorExecutionQueueItemId?: EntityId | null;
  waitingForExecutionQueueItemId?: EntityId | null;
  WaitingForExecutionQueueItemId?: EntityId | null;
  blockingOperationalTask?: ExecutionQueueTaskReferenceDto | null;
  waitingForResource?: string;
  WaitingForResource?: string;
  waitingReasonCode?: string;
  WaitingReasonCode?: string;
  summary?: string;
  Summary?: string;
  payloadJson?: string;
  PayloadJson?: string;
  resultJson?: string;
  ResultJson?: string;
  availableAt?: string;
  AvailableAt?: string;
  createdAt?: string;
  CreatedAt?: string;
  startedAt?: string | null;
  StartedAt?: string | null;
  finishedAt?: string | null;
  FinishedAt?: string | null;
  progressPercent?: number;
  ProgressPercent?: number;
  progressCurrent?: number;
  ProgressCurrent?: number;
  progressTotal?: number;
  ProgressTotal?: number;
  errorMessage?: string;
  ErrorMessage?: string;
  correlationId?: string;
  CorrelationId?: string;
  snapshot?: AccessChangeSnapshotDto | null;
  Snapshot?: AccessChangeSnapshotDto | null;
  workerDispatch?: WorkerDispatchDecisionDto | null;
  WorkerDispatch?: WorkerDispatchDecisionDto | null;
  decisionCapability?: AccessChangeTaskDecisionCapabilityDto | null;
  DecisionCapability?: AccessChangeTaskDecisionCapabilityDto | null;
  waitingResourceReference?: ExecutionQueueResourceReferenceDto | null;
  WaitingResourceReference?: ExecutionQueueResourceReferenceDto | null;
  childSummary?: ExecutionQueueChildSummaryDto | null;
  ChildSummary?: ExecutionQueueChildSummaryDto | null;
}

export interface AccessChangeOperationalTotalsDto {
  total?: number;
  Total?: number;
  initialScopeImpacts?: number;
  InitialScopeImpacts?: number;
  pendingApproval?: number;
  PendingApproval?: number;
  approvedReady?: number;
  ApprovedReady?: number;
  runningOrFailed?: number;
  RunningOrFailed?: number;
}

export interface AccessChangeOperationalPageDto {
  items?: AccessChangeTaskDto[];
  Items?: AccessChangeTaskDto[];
  total?: number;
  Total?: number;
  page?: number;
  Page?: number;
  pageSize?: number;
  PageSize?: number;
  totals?: AccessChangeOperationalTotalsDto;
  Totals?: AccessChangeOperationalTotalsDto;
}

export interface ActionGovernancePolicyDto {
  currentSysUserCanApprove?: boolean;
  CurrentSysUserCanApprove?: boolean;
}
