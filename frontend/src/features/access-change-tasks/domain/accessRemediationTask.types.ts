import type { ApprovalCycleHistory } from '@/shared/governed-operations/approvalFlow';
import type { ApprovalFlow } from '@/shared/governed-operations/approvalFlow';
import type { ChangeReviewContext } from '@/shared/governed-operations/changeReview';
import type { EntityId } from '@/shared/entityId';
import type { WorkerDispatchDecision } from './accessChangeTask.types';
import type { OperationActionCapability } from '@/shared/governed-operations/operationActionCapability';

export type AccessRemediationActionCapabilities = {
  [Action in keyof AccessRemediationCapability]: OperationActionCapability;
};

export type AccessRemediationGrouping = 'status' | 'type' | 'severity' | 'campaign' | 'none';

export type AccessRemediationActionKind =
  | 'detail'
  | 'assign'
  | 'provide-reason'
  | 'approve'
  | 'reject'
  | 'queue'
  | 'observe'
  | 'resolve-manual'
  | 'recover-sap'
  | 'manual'
  | 'exception'
  | 'verify-success'
  | 'verify-failure'
  | 'reopen'
  | 'recalculate';

export interface AccessRemediationActionDialogState {
  action: AccessRemediationActionKind;
  task: AccessRemediationTask;
}

export interface AccessRemediationActionForm {
  comment: string;
  responsibleSysUserId: string;
  resultSummary: string;
  evidenceReference: string;
  expiresAt: string;
  remoteExecutionFinished: boolean;
}

export interface AccessRemediationApproval {
  approverSysUserId: EntityId;
  approver: string;
  approverPersonName?: string;
  approverAccountDisplayName?: string;
  comment: string;
  approvedAt: string;
}

export interface AccessRemediationObservation {
  executionQueueItemId: EntityId;
  status: string;
  startedAt: string | null;
  finishedAt: string | null;
  resultJson: string;
  errorMessage: string;
}

export interface AccessRemediationCapability {
  canAssign: { allowed: boolean; blockReason?: string };
  canApprove: { allowed: boolean; blockReason?: string };
  canReject: { allowed: boolean; blockReason?: string };
  canReopen: { allowed: boolean; blockReason?: string };
  canRecalculate: { allowed: boolean; blockReason?: string };
  canCompleteManual: { allowed: boolean; blockReason?: string };
  canRegisterException: { allowed: boolean; blockReason?: string };
  canVerify: { allowed: boolean; blockReason?: string };
  canObserve: { allowed: boolean; blockReason?: string };
  canRecoverSap: { allowed: boolean; blockReason?: string };
  canQueue: { allowed: boolean; blockReason?: string };
  canBulkSelect: { allowed: boolean; blockReason?: string };
}

export interface AccessRemediationTask {
  rowVersion?: string;
  canSupplyOperationReason?: boolean;
  operationReasonInitiator?: string | null;
  operationReasonAuthor?: string | null;
  operationReasonContext?: { origin: string; initiatorKind: string; initiatorUserId: string | null;
    authorKind: string; authorUserId: string | null; originTaskId: string | null; required: boolean } | null;
  pendingOperations?: import('@/shared/governed-operations/governedOperationSchema').GovernedOperationSummary[];
  synchronizationPrerequisites?: import('@/shared/governed-operations/accessSynchronizationPrerequisite').AccessSynchronizationPrerequisite[];
  administrativeClosure?: import('@/features/worker-operations/api/workerOperations.dto').AdministrativeClosureInfo | null;
  actionCapabilities?: AccessRemediationActionCapabilities | null;
  changeContext?: ChangeReviewContext | null;
  approvalFlow?: ApprovalFlow | null;
  previousApprovalCycles?: ApprovalCycleHistory[];
  canDecideApproval?: boolean;
  id: EntityId;
  taskNumber: string;
  remediationType: string;
  status: string;
  recommendedAction: string;
  certificationCampaignId: EntityId | null;
  campaignName: string;
  certificationCampaignRunId: EntityId | null;
  runNumber: string;
  certificationItemId: EntityId | null;
  accessDeviationId: EntityId | null;
  personId: EntityId | null;
  person: string;
  accountId: EntityId | null;
  account: string;
  businessApplicationId: EntityId | null;
  application: string;
  technicalRoleId: EntityId | null;
  role: string;
  technicalPermissionId: EntityId | null;
  technicalPermission: string;
  severity: string;
  criticality: string;
  createdAt: string;
  dueDate: string | null;
  executedAt: string | null;
  verifiedAt: string | null;
  resultSummary: string;
  evidenceReference: string;
  comment: string;
  errorMessage: string;
  isAutomatic: boolean;
  isDryRunOnly: boolean;
  requiredApprovalCount: number;
  approvalCount: number;
  responsibleSysUserId: EntityId | null;
  responsibleSysUser: string;
  responsiblePersonName?: string;
  responsibleAccountDisplayName?: string;
  effectiveGovernancePolicyName: string;
  requiresJustification: boolean;
  justification: string;
  requiresEvidence: boolean;
  executionQueueItemId: EntityId | null;
  executionQueueStatus: string;
  executionProgressPercent: number;
  executionProgressMessage: string;
  executionErrorMessage: string;
  workerDispatch: WorkerDispatchDecision | null;
  approvals: AccessRemediationApproval[];
  retryBlockReason: string | null;
  queueBlockReason: string | null;
  canObserve: boolean;
  canResolveManualFailure?: boolean;
  observation: AccessRemediationObservation | null;
  sapRecovery: { attemptId: EntityId; resolvedAt: string | null } | null;
  // Functional derived fields:
  operationLabel: string;
  capabilities: AccessRemediationCapability;
}

export interface AccessRemediationTotals {
  persons: number;
  pending: number;
  approved: number;
  scheduled: number;
  failed: number;
  verified: number;
}

export interface AccessRemediationPage {
  items: AccessRemediationTask[];
  total: number;
  page: number;
  pageSize: number;
  totals: AccessRemediationTotals;
}

export interface AccessRemediationEvent {
  operationReason?: string | null;
  operationReasonOrigin?: string | null;
  operationReasonAuthor?: string | null;
  operationReasonInitiator?: string | null;
  operationReasonAuthorPersonName?: string;
  operationReasonInitiatorPersonName?: string;
  operationReasonAuthorAccountDisplayName?: string;
  operationReasonInitiatorAccountDisplayName?: string;
  id: string;
  timestamp: string;
  action: string;
  actor: string;
  actorPersonName?: string;
  actorAccountDisplayName?: string;
  details: string;
  result: string;
  eventCode: string;
}
