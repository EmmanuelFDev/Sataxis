import type {
  AccessRemediationApprovalOperationalRowDto,
  AccessRemediationEventDto,
  AccessRemediationObservationSummaryDto,
  AccessRemediationOperationalPageDto,
  AccessRemediationOperationalRowDto,
} from '../api/accessRemediationTasks.dto';
import type {
  AccessRemediationApproval,
  AccessRemediationEvent,
  AccessRemediationObservation,
  AccessRemediationPage,
  AccessRemediationTask,
} from './accessRemediationTask.types';
import { mapWorkerDispatch } from './accessChangeTask.mapper';
import { evaluateRemediationCapabilities } from './accessRemediationTask.capabilities';
import { formatAuditAction } from '@/features/audit/domain/auditActionPresentation';

function readString(value: unknown): string {
  return value !== undefined && value !== null ? String(value).trim() : '';
}

function readNumber(value: unknown, fallback: number = 0): number {
  if (value === undefined || value === null || value === '') return fallback;
  const num = Number(value);
  return Number.isFinite(num) ? num : fallback;
}

export function mapApproval(dto: AccessRemediationApprovalOperationalRowDto): AccessRemediationApproval {
  return {
    approverSysUserId: dto.approverSysUserId ?? dto.ApproverSysUserId ?? '',
    approver: readString(dto.approver ?? dto.Approver),
    approverPersonName: dto.approverPersonName ?? undefined,
    approverAccountDisplayName: dto.approverAccountDisplayName ?? undefined,
    comment: readString(dto.comment ?? dto.Comment),
    approvedAt: readString(dto.approvedAt ?? dto.ApprovedAt),
  };
}

export function mapObservation(
  dto: AccessRemediationObservationSummaryDto | null | undefined
): AccessRemediationObservation | null {
  if (!dto) return null;
  return {
    executionQueueItemId: dto.executionQueueItemId ?? dto.ExecutionQueueItemId ?? '',
    status: readString(dto.status ?? dto.Status),
    startedAt: dto.startedAt ?? dto.StartedAt ?? null,
    finishedAt: dto.finishedAt ?? dto.FinishedAt ?? null,
    resultJson: readString(dto.resultJson ?? dto.ResultJson),
    errorMessage: readString(dto.errorMessage ?? dto.ErrorMessage),
  };
}

export function mapAccessRemediationTask(dto: AccessRemediationOperationalRowDto): AccessRemediationTask {
  const approvalsRaw = dto.approvals ?? dto.Approvals ?? [];
  const approvals = approvalsRaw.map(mapApproval);
  const remediationType = readString(dto.remediationType ?? dto.RemediationType);
  const operationLabel = readString(dto.operationLabel ?? dto.OperationLabel) || 'Operación de acceso';

  const baseTask = {
    rowVersion: dto.rowVersion,
    canSupplyOperationReason: dto.canSupplyOperationReason === true,
    operationReasonInitiator: dto.operationReasonInitiator ?? null,
    operationReasonAuthor: dto.operationReasonAuthor ?? null,
    operationReasonContext: dto.operationReasonContext ?? null,
    pendingOperations: dto.pendingOperations ?? [],
    synchronizationPrerequisites: dto.synchronizationPrerequisites ?? [],
    administrativeClosure: dto.administrativeClosure ?? null,
    actionCapabilities: dto.actionCapabilities ?? null,
    changeContext: dto.changeContext ?? null,
    approvalFlow: dto.approvalFlow ?? null,
    previousApprovalCycles: dto.previousApprovalCycles ?? [],
    id: dto.id ?? dto.Id ?? '',
    taskNumber: readString(dto.taskNumber ?? dto.TaskNumber),
    remediationType,
    status: readString(dto.status ?? dto.Status),
    recommendedAction: readString(dto.recommendedAction ?? dto.RecommendedAction),
    certificationCampaignId: dto.certificationCampaignId ?? dto.CertificationCampaignId ?? null,
    campaignName: readString(dto.campaignName ?? dto.CampaignName),
    certificationCampaignRunId: dto.certificationCampaignRunId ?? dto.CertificationCampaignRunId ?? null,
    runNumber: readString(dto.runNumber ?? dto.RunNumber),
    certificationItemId: dto.certificationItemId ?? dto.CertificationItemId ?? null,
    accessDeviationId: dto.accessDeviationId ?? dto.AccessDeviationId ?? null,
    personId: dto.personId ?? dto.PersonId ?? null,
    person: readString(dto.person ?? dto.Person),
    accountId: dto.accountId ?? dto.AccountId ?? null,
    account: readString(dto.account ?? dto.Account),
    businessApplicationId: dto.businessApplicationId ?? dto.BusinessApplicationId ?? null,
    application: readString(dto.application ?? dto.Application),
    technicalRoleId: dto.technicalRoleId ?? dto.TechnicalRoleId ?? null,
    role: readString(dto.role ?? dto.Role),
    technicalPermissionId: dto.technicalPermissionId ?? dto.TechnicalPermissionId ?? null,
    technicalPermission: readString(dto.technicalPermission ?? dto.TechnicalPermission),
    severity: readString(dto.severity ?? dto.Severity),
    criticality: readString(dto.criticality ?? dto.Criticality),
    createdAt: readString(dto.createdAt ?? dto.CreatedAt),
    dueDate: dto.dueDate ?? dto.DueDate ?? null,
    executedAt: dto.executedAt ?? dto.ExecutedAt ?? null,
    verifiedAt: dto.verifiedAt ?? dto.VerifiedAt ?? null,
    resultSummary: readString(dto.resultSummary ?? dto.ResultSummary),
    evidenceReference: readString(dto.evidenceReference ?? dto.EvidenceReference),
    comment: readString(dto.comment ?? dto.Comment),
    errorMessage: readString(dto.errorMessage ?? dto.ErrorMessage),
    isAutomatic: Boolean(dto.isAutomatic ?? dto.IsAutomatic),
    isDryRunOnly: Boolean(dto.isDryRunOnly ?? dto.IsDryRunOnly),
    requiredApprovalCount: readNumber(dto.requiredApprovalCount ?? dto.RequiredApprovalCount, 0),
    canDecideApproval: dto.canDecideApproval === true,
    approvalCount: readNumber(dto.approvalCount ?? dto.ApprovalCount, 0),
    responsibleSysUserId: dto.responsibleSysUserId ?? dto.ResponsibleSysUserId ?? null,
    responsibleSysUser: readString(dto.responsibleSysUser ?? dto.ResponsibleSysUser),
    responsiblePersonName: dto.responsiblePersonName ?? undefined,
    responsibleAccountDisplayName: dto.responsibleAccountDisplayName ?? undefined,
    effectiveGovernancePolicyName: readString(dto.effectiveGovernancePolicyName ?? dto.EffectiveGovernancePolicyName),
    requiresJustification: Boolean(dto.requiresJustification ?? dto.RequiresJustification),
    justification: readString(dto.justification ?? dto.Justification),
    requiresEvidence: Boolean(dto.requiresEvidence ?? dto.RequiresEvidence),
    executionQueueItemId: dto.executionQueueItemId ?? dto.ExecutionQueueItemId ?? null,
    executionQueueStatus: readString(dto.executionQueueStatus ?? dto.ExecutionQueueStatus),
    executionProgressPercent: readNumber(dto.executionProgressPercent ?? dto.ExecutionProgressPercent, 0),
    executionProgressMessage: readString(dto.executionProgressMessage ?? dto.ExecutionProgressMessage),
    executionErrorMessage: readString(dto.executionErrorMessage ?? dto.ExecutionErrorMessage),
    workerDispatch: mapWorkerDispatch(dto.workerDispatch ?? dto.WorkerDispatch),
    approvals,
    retryBlockReason: dto.retryBlockReason ?? dto.RetryBlockReason ?? null,
    queueBlockReason: dto.queueBlockReason ?? dto.QueueBlockReason ?? null,
    canObserve: Boolean(dto.canObserve ?? dto.CanObserve),
    canResolveManualFailure: dto.canResolveManualFailure === true,
    observation: mapObservation(dto.observation ?? dto.Observation),
    sapRecovery: dto.sapRecovery ?? null,
  };

  const capabilities = evaluateRemediationCapabilities(baseTask);

  return {
    ...baseTask,
    operationLabel,
    capabilities,
  };
}

export function mapAccessRemediationPage(dto: AccessRemediationOperationalPageDto): AccessRemediationPage {
  const rawItems = dto.items ?? dto.Items ?? [];
  const items = rawItems.map(mapAccessRemediationTask);
  const total = readNumber(dto.total ?? dto.Total, items.length);
  const page = readNumber(dto.page ?? dto.Page, 1);
  const pageSize = readNumber(dto.pageSize ?? dto.PageSize, 50);

  const rawTotals = dto.totals ?? dto.Totals;
  const totals = {
    persons: readNumber(rawTotals?.persons ?? rawTotals?.Persons, 0),
    pending: readNumber(rawTotals?.pending ?? rawTotals?.Pending, 0),
    approved: readNumber(rawTotals?.approved ?? rawTotals?.Approved, 0),
    scheduled: readNumber(rawTotals?.scheduled ?? rawTotals?.Scheduled, 0),
    failed: readNumber(rawTotals?.failed ?? rawTotals?.Failed, 0),
    verified: readNumber(rawTotals?.verified ?? rawTotals?.Verified, 0),
  };

  return {
    items,
    total,
    page,
    pageSize,
    totals,
  };
}

export function mapAccessRemediationEvent(dto: AccessRemediationEventDto): AccessRemediationEvent {
  const action = readString(dto.action ?? dto.Action);
  return {
    id: String(dto.id ?? dto.Id ?? ''),
    timestamp: readString(dto.timestamp ?? dto.Timestamp),
    action: action === 'RemediationReasonProvided' ? 'registró el Motivo'
      : action === 'RemediationResponsibleAssigned' ? 'asignó el responsable'
      : action === 'RemediationRecalculated' ? 'recalculó la operación'
      : action === 'RemediationGovernanceRefreshed' ? 'actualizó la política de aprobación'
      : action === 'RemediationGovernanceReviewRequired' ? 'marcó la aprobación para revisar'
      : action === 'RemediationSapRecoveryQueued' ? 'Se solicitó la recuperación SAP'
      : action === 'SapRoleOutcomeResolved' ? 'Se resolvió el bloqueo SAP' : formatAuditAction(action),
    actor: readString(dto.actor ?? dto.Actor),
    actorPersonName: dto.actorPersonName ?? undefined,
    actorAccountDisplayName: dto.actorAccountDisplayName ?? undefined,
    operationReason: dto.operationReason,
    operationReasonOrigin: dto.operationReasonOrigin,
    operationReasonAuthor: dto.operationReasonAuthor,
    operationReasonInitiator: dto.operationReasonInitiator,
    operationReasonAuthorPersonName: dto.operationReasonAuthorPersonName ?? undefined,
    operationReasonInitiatorPersonName: dto.operationReasonInitiatorPersonName ?? undefined,
    operationReasonAuthorAccountDisplayName: dto.operationReasonAuthorAccountDisplayName ?? undefined,
    operationReasonInitiatorAccountDisplayName: dto.operationReasonInitiatorAccountDisplayName ?? undefined,
    details: readString(dto.details ?? dto.Details),
    result: readString(dto.result ?? dto.Result),
    eventCode: readString(dto.eventCode ?? dto.EventCode),
  };
}
