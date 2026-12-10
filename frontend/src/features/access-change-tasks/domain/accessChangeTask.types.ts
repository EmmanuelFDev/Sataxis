import type { ApprovalCycleHistory } from '@/shared/governed-operations/approvalFlow';
import type { ApprovalFlow } from '@/shared/governed-operations/approvalFlow';
import type { ChangeReviewContext } from '@/shared/governed-operations/changeReview';
import type { EntityId } from '@/shared/entityId';
import type { OperationReasonMode } from '@/features/access-approval-policy/domain/accessApprovalPolicyTypes';
import type { NotificationResourceLink } from '@/features/notifications/notificationTypes';

export type AccessChangeTaskSelection =
  | { kind: 'model'; id: EntityId }
  | { kind: 'remediation'; id: EntityId };

export type AccessChangeTaskGrouping = 'status' | 'changeType' | 'entity' | 'none';

export interface AccessChangeSnapshot {
  status: string;
  beforeJson: string;
  afterJson: string;
  effectiveJson?: string;
  reversalJson: string;
  createdAt: string;
  appliedAt: string | null;
  revertedAt: string | null;
  baseSnapshotHash: string;
  effectiveSnapshotHash: string;
  revision: number;
  rebasedFromExecutionQueueItemId: EntityId | null;
}

export interface WorkerDispatchDecision {
  group: string;
  mode: string;
  status: string;
  blockReason: string;
  policy: string;
  approvalCount: number;
  requiredApprovalCount: number;
  decidedAt: string | null;
  canRetry: boolean;
}

export interface AccessChangeTaskCapability {
  canApprove: boolean;
  canReject: boolean;
  blockReason: string;
  canSchedule: boolean;
  scheduleBlockReason: string;
  canApply: boolean;
  applyBlockReason: string;
  canRevert: boolean;
  revertBlockReason: string;
  canRetryDispatch: boolean;
  retryDispatchBlockReason: string;
  canExtendAgileExpiration: boolean;
  extendExpirationReasonMode?: OperationReasonMode | null;
  canAcknowledgeAgileExpiration: boolean;
  extendExpirationBlockReason?: string;
  acknowledgeExpirationBlockReason?: string;
}

export interface ExecutionQueueResourceReference {
  entityType: string;
  entityId: EntityId;
  displayName: string;
  secondaryText: string;
}

export interface ExecutionQueueDescendantSummary {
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
  firstUnfinishedChildPublicId: EntityId | null;
  firstFailedChildPublicId: EntityId | null;
}

export interface ParsedModelPayload {
  reason: string;
  positionName: string;
  roleName: string;
  sourceName: string;
  entityType: string;
  action: string;
  affectedPersons: number;
  expirationAt: string | null;
  sourceType: string;
  requiresAcknowledgement: boolean;
  rawJson: string;
}

export interface ParsedModelResult {
  approved: boolean;
  approvalCount: number;
  requiredApprovalCount: number;
  acknowledged: boolean;
  extended: boolean;
  queued: number | null;
  applied: number | null;
  failed: number;
  reconciledPersons: number | null;
  rawJson: string;
}

export interface ModelChangeScopePresentation {
  primary: string;
  secondary: string;
  detail?: string;
  title: string;
}

export interface ModelChangeApprovalRequirement extends ApprovalFlow {
  entityType?: string | null;
  scopeKey?: string | null;
  operationType: string;
  policyId: string | null;
}

export interface ModelChangeApplication {
  executor?: 'Api' | 'Worker';
  applicationRowVersion?: string;
  applicationStatus?: 'PendingReason' | 'PendingApproval' | 'Accepted' | 'Scheduled' | 'Failed' | 'Applied' | 'Rejected' | 'Withdrawn';
  approvalStatus?: 'NotRequired' | 'Pending' | 'Approved' | 'Rejected' | 'Withdrawn';
  workerJobId?: EntityId | null;
}

export interface AccessChangeTask extends ModelChangeApplication {
  pendingOperations?: import('@/shared/governed-operations/governedOperationSchema').GovernedOperationSummary[];
  resources?: NotificationResourceLink[];
  changeContext?: ChangeReviewContext | null;
  approvalRequirements: ModelChangeApprovalRequirement[];
  previousApprovalCycles?: ApprovalCycleHistory[];
  id: EntityId;
  jobType: string;
  operationType: string;
  status: string;
  entityType: string;
  entitySequence: number | null;
  predecessorExecutionQueueItemId: EntityId | null;
  waitingForExecutionQueueItemId: EntityId | null;
  blockingOperationalTask?: import('@/features/worker-operations/api/workerOperations.dto').ExecutionQueueTaskReferenceDto | null;
  waitingForResource: string;
  waitingReasonCode: string;
  summary: string;
  payloadJson: string;
  resultJson: string;
  availableAt: string;
  createdAt: string;
  startedAt: string | null;
  finishedAt: string | null;
  progressPercent: number;
  progressCurrent: number;
  progressTotal: number;
  errorMessage: string;
  correlationId: string;
  snapshot: AccessChangeSnapshot | null;
  workerDispatch: WorkerDispatchDecision | null;
  decisionCapability: AccessChangeTaskCapability;
  waitingResourceReference: ExecutionQueueResourceReference | null;
  childSummary: ExecutionQueueDescendantSummary | null;
  // Pre-calculated & functional parsed fields:
  parsedPayload: ParsedModelPayload;
  parsedResult: ParsedModelResult;
  scope: ModelChangeScopePresentation;
  isAgileExpiration: boolean;
  requiresAcknowledgement: boolean;
  isAcknowledged: boolean;
  displayTitle: string;
  displayEntity: string;
  operationTranslated: string;
}

export interface AccessChangeOperationalTotals {
  total: number;
  initialScopeImpacts: number;
  pendingApproval: number;
  approvedReady: number;
  runningOrFailed: number;
}

export interface AccessChangeOperationalPage {
  items: AccessChangeTask[];
  total: number;
  page: number;
  pageSize: number;
  totals: AccessChangeOperationalTotals;
}

export interface AccessChangeTaskEvent {
  id: string;
  timestamp: string;
  level: string;
  message: string;
  detailsJson: string;
  queueName?: string;
  status?: string;
  lockedByWorkerName?: string;
}
