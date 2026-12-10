import {
  actionGovernanceEntityLabel,
  actionGovernanceOperationLabel,
} from '@/features/access-approval-policy/domain/actionGovernancePresentation';
import type {
  AccessChangeOperationalPageDto,
  AccessChangeSnapshotDto,
  AccessChangeTaskDecisionCapabilityDto,
  AccessChangeTaskDto,
  ExecutionQueueResourceReferenceDto,
  WorkerDispatchDecisionDto,
} from '../api/accessChangeTasks.dto';
import type {
  AccessChangeOperationalPage,
  AccessChangeSnapshot,
  AccessChangeTask,
  AccessChangeTaskCapability,
  ExecutionQueueDescendantSummary,
  ExecutionQueueResourceReference,
  ModelChangeScopePresentation,
  ParsedModelPayload,
  ParsedModelResult,
  WorkerDispatchDecision,
} from './accessChangeTask.types';

function readString(value: unknown): string {
  return value !== undefined && value !== null ? String(value).trim() : '';
}

function readNumber(value: unknown, fallback: number = 0): number {
  if (value === undefined || value === null || value === '') return fallback;
  const num = Number(value);
  return Number.isFinite(num) ? num : fallback;
}

function readOptionalCount(record: Record<string, unknown> | null, ...keys: string[]): number | null {
  if (!record) return null;
  for (const key of keys) {
    const pascal = key.charAt(0).toUpperCase() + key.slice(1);
    const raw = record[key] ?? record[pascal];
    if (raw === undefined || raw === null || raw === '') continue;
    if (typeof raw !== 'number' && typeof raw !== 'string') continue;
    const value = Number(raw);
    if (Number.isSafeInteger(value) && value >= 0) return value;
  }
  return null;
}

function parseJsonSafe(raw: string | undefined): Record<string, unknown> {
  if (!raw?.trim()) return {};
  try {
    const parsed = JSON.parse(raw);
    return parsed && typeof parsed === 'object' ? (parsed as Record<string, unknown>) : {};
  } catch {
    return {};
  }
}

export function parseModelPayload(rawJson: string): ParsedModelPayload {
  const json = parseJsonSafe(rawJson);
  const reason = typeof json.reason === 'string' ? json.reason.trim() : '';
  const positionName = readString(json.positionName ?? json.PositionName);
  const roleName = readString(json.roleName ?? json.RoleName);
  const sourceName = readString(json.sourceName ?? json.SourceName);
  const entityType = readString(json.entityType ?? json.EntityType);
  const action = readString(json.action ?? json.Action);
  const affectedPersons = readNumber(json.affectedPersons ?? json.AffectedPersons, 0);
  const expirationAt = json.expirationAt || json.ExpirationAt ? String(json.expirationAt ?? json.ExpirationAt) : null;
  const sourceType = readString(json.sourceType ?? json.SourceType);
  const requiresAcknowledgement = Boolean(json.requiresAcknowledgement ?? json.RequiresAcknowledgement);

  return {
    reason,
    positionName,
    roleName,
    sourceName,
    entityType,
    action,
    affectedPersons,
    expirationAt,
    sourceType,
    requiresAcknowledgement,
    rawJson,
  };
}

export function parseModelResult(rawJson: string): ParsedModelResult {
  const json = parseJsonSafe(rawJson);
  const approved = Boolean(json.approved ?? json.Approved);
  const approvalCount = readNumber(json.approvalCount ?? json.ApprovalCount, 0);
  const requiredApprovalCount = readNumber(json.requiredApprovalCount ?? json.RequiredApprovalCount, 0);
  const acknowledged = Boolean(json.acknowledged ?? json.Acknowledged);
  const extended = Boolean(json.extended ?? json.Extended);
  const queued = readOptionalCount(json, 'queued');
  const applied = readOptionalCount(json, 'applied', 'processed');
  const failed = readNumber(json.failed ?? json.Failed, 0);
  const reconciledPersons = readOptionalCount(json, 'reconciledPersons');

  return {
    approved,
    approvalCount,
    requiredApprovalCount,
    acknowledged,
    extended,
    queued,
    applied,
    failed,
    reconciledPersons,
    rawJson,
  };
}

function formatPersons(count: number): string {
  if (count <= 0) return 'Sin Identidades';
  if (count === 1) return '1 Identidad';
  return `${count} Identidades`;
}

export function calculateScopePresentation(
  status: string,
  _progressPercent: number,
  progressCurrent: number,
  progressTotal: number,
  payload: ParsedModelPayload,
  result: ParsedModelResult,
  childSummary: ExecutionQueueDescendantSummary | null = null,
): ModelChangeScopePresentation {
  const initial = payload.affectedPersons;
  const title = 'Identidades alcanzadas por este cambio de modelo.';

  if (['Cancelled', 'Rejected'].includes(status)) {
    return {
      primary: formatPersons(initial),
      secondary: status === 'Cancelled' ? 'Cancelada' : 'Rechazada',
      title,
    };
  }
  if (status === 'Running') {
    const total = progressTotal > 0 ? progressTotal : initial;
    return {
      primary: `${progressCurrent} de ${formatPersons(total)}`,
      secondary: 'En ejecución',
      title,
    };
  }
  if (status === 'Completed') {
    const count = result.reconciledPersons ?? (result.applied ?? initial);
    const failedDerived = (childSummary?.failedRequiringAttention ?? childSummary?.failed ?? 0)
      + (childSummary?.rejected ?? 0);
    const activeDerived = (childSummary?.pending ?? 0)
      + (childSummary?.running ?? 0)
      + (childSummary?.paused ?? 0);
    return {
      primary: formatPersons(count),
      secondary: failedDerived > 0
        ? 'Con errores derivados'
        : activeDerived > 0
          ? 'Procesamiento derivado en curso'
          : result.failed > 0
            ? `${result.failed} con error`
            : 'Alcance procesado',
      title,
    };
  }
  if (status === 'Failed') {
    const count = result.reconciledPersons ?? initial;
    return {
      primary: formatPersons(count),
      secondary: result.failed > 0 ? `${result.failed} con error` : 'Fallida',
      title,
    };
  }
  return {
    primary: formatPersons(initial),
    secondary: 'Identidades alcanzadas',
    title,
  };
}

export function translateOperationType(
  op: string,
  _jobType: string,
  entityType = '',
  operationLabel?: string | null,
): string {
  return actionGovernanceOperationLabel(entityType, op, operationLabel);
}

export function mapSnapshot(dto: AccessChangeSnapshotDto | null | undefined): AccessChangeSnapshot | null {
  if (!dto) return null;
  return {
    status: readString(dto.status ?? dto.Status),
    beforeJson: readString(dto.beforeJson ?? dto.BeforeJson),
    afterJson: readString(dto.afterJson ?? dto.AfterJson),
    effectiveJson: readString(dto.effectiveJson ?? dto.EffectiveJson),
    reversalJson: readString(dto.reversalJson ?? dto.ReversalJson),
    createdAt: readString(dto.createdAt ?? dto.CreatedAt),
    appliedAt: dto.appliedAt ?? dto.AppliedAt ?? null,
    revertedAt: dto.revertedAt ?? dto.RevertedAt ?? null,
    baseSnapshotHash: readString(dto.baseSnapshotHash ?? dto.BaseSnapshotHash),
    effectiveSnapshotHash: readString(dto.effectiveSnapshotHash ?? dto.EffectiveSnapshotHash),
    revision: readNumber(dto.revision ?? dto.Revision, 1),
    rebasedFromExecutionQueueItemId: dto.rebasedFromExecutionQueueItemId ?? dto.RebasedFromExecutionQueueItemId ?? null,
  };
}

export function mapWorkerDispatch(dto: WorkerDispatchDecisionDto | null | undefined): WorkerDispatchDecision | null {
  if (!dto) return null;
  return {
    group: readString(dto.group ?? dto.Group),
    mode: readString(dto.mode ?? dto.Mode),
    status: readString(dto.status ?? dto.Status),
    blockReason: readString(dto.blockReason ?? dto.BlockReason),
    policy: readString(dto.policy ?? dto.Policy),
    approvalCount: readNumber(dto.approvalCount ?? dto.ApprovalCount, 0),
    requiredApprovalCount: readNumber(dto.requiredApprovalCount ?? dto.RequiredApprovalCount, 0),
    decidedAt: dto.decidedAt ?? dto.DecidedAt ?? null,
    canRetry: Boolean(dto.canRetry ?? dto.CanRetry),
  };
}

export function mapCapability(
  dto: AccessChangeTaskDecisionCapabilityDto | null | undefined,
  isAgileExp: boolean,
  status: string
): AccessChangeTaskCapability {
  const canApprove = Boolean(dto?.canApprove ?? dto?.CanApprove);
  const canReject = Boolean(dto?.canReject ?? dto?.CanReject);
  const canSchedule = Boolean(dto?.canSchedule ?? dto?.CanSchedule);
  const canApply = Boolean(dto?.canApply ?? dto?.CanApply);
  const canRevert = Boolean(dto?.canRevert ?? dto?.CanRevert);
  const canRetryDispatch = Boolean(dto?.canRetryDispatch ?? dto?.CanRetryDispatch);

  return {
    canApprove,
    canReject,
    blockReason: readString(dto?.blockReason ?? dto?.BlockReason),
    canSchedule,
    scheduleBlockReason: readString(dto?.scheduleBlockReason ?? dto?.ScheduleBlockReason),
    canApply,
    applyBlockReason: readString(dto?.applyBlockReason ?? dto?.ApplyBlockReason),
    canRevert,
    revertBlockReason: readString(dto?.revertBlockReason ?? dto?.RevertBlockReason),
    canRetryDispatch,
    retryDispatchBlockReason: readString(dto?.retryDispatchBlockReason ?? dto?.RetryDispatchBlockReason),
    canExtendAgileExpiration: isAgileExp && dto?.canExtendExpiration === true
      && !['Queued', 'Running', 'Completed', 'Cancelled', 'Rejected'].includes(status),
    extendExpirationReasonMode: dto?.extendExpirationReasonMode,
    canAcknowledgeAgileExpiration: isAgileExp && dto?.canAcknowledgeExpiration === true && status === 'Completed',
    extendExpirationBlockReason: dto?.extendExpirationBlockReason,
    acknowledgeExpirationBlockReason: dto?.acknowledgeExpirationBlockReason,
  };
}

export function mapResourceReference(
  dto: ExecutionQueueResourceReferenceDto | null | undefined
): ExecutionQueueResourceReference | null {
  if (!dto) return null;
  return {
    entityType: readString(dto.entityType ?? dto.EntityType),
    entityId: dto.entityId ?? dto.EntityId ?? '',
    displayName: readString(dto.displayName ?? dto.DisplayName),
    secondaryText: readString(dto.secondaryText ?? dto.SecondaryText),
  };
}

export function mapAccessChangeTask(dto: AccessChangeTaskDto): AccessChangeTask {
  const id = dto.id ?? dto.Id ?? '';
  const jobType = readString(dto.jobType ?? dto.JobType);
  const operationType = readString(dto.operationType ?? dto.OperationType);
  const status = readString(dto.status ?? dto.Status);
  const entityType = readString(dto.entityType ?? dto.EntityType);
  const summary = readString(dto.summary ?? dto.Summary);
  const payloadJson = readString(dto.payloadJson ?? dto.PayloadJson);
  const resultJson = readString(dto.resultJson ?? dto.ResultJson);
  const progressPercent = readNumber(dto.progressPercent ?? dto.ProgressPercent, 0);
  const progressCurrent = readNumber(dto.progressCurrent ?? dto.ProgressCurrent, 0);
  const progressTotal = readNumber(dto.progressTotal ?? dto.ProgressTotal, 0);
  const childSummaryDto = dto.childSummary ?? dto.ChildSummary;
  const childSummary = childSummaryDto ? {
    total: readNumber(childSummaryDto.total, 0),
    pending: readNumber(childSummaryDto.pending, 0),
    running: readNumber(childSummaryDto.running, 0),
    paused: readNumber(childSummaryDto.paused, 0),
    completed: readNumber(childSummaryDto.completed, 0),
    failed: readNumber(childSummaryDto.failed, 0),
    failedRequiringAttention: childSummaryDto.failedRequiringAttention,
    historicalFailed: childSummaryDto.historicalFailed,
    rejected: readNumber(childSummaryDto.rejected, 0),
    cancelled: readNumber(childSummaryDto.cancelled, 0),
    firstUnfinishedChildPublicId: childSummaryDto.firstUnfinishedChildPublicId ?? null,
    firstFailedChildPublicId: childSummaryDto.firstFailedChildPublicId ?? null,
  } : null;

  const parsedPayload = parseModelPayload(payloadJson);
  const parsedResult = parseModelResult(resultJson);

  const isAgileExpiration =
    entityType.startsWith('AgileExpiration:') ||
    parsedPayload.entityType === 'AgileExpiration' ||
    Boolean(parsedPayload.sourceType && parsedPayload.expirationAt);

  const operationLabel = readString(dto.operationLabel ?? dto.OperationLabel);
  const actionLabel = readString(dto.actionLabel);
  const displayTitle = readString(dto.displayTitle ?? dto.DisplayTitle) || operationLabel || 'Cambio de modelo';

  let displayEntity = '';
  if (parsedPayload.positionName) {
    displayEntity = parsedPayload.positionName;
  } else if (parsedPayload.roleName) {
    displayEntity = parsedPayload.roleName;
  } else if (parsedPayload.sourceName) {
    displayEntity = parsedPayload.sourceName;
  } else if (entityType) {
    displayEntity = actionGovernanceEntityLabel(entityType);
  }

  const scope = calculateScopePresentation(
    status,
    progressPercent,
    progressCurrent,
    progressTotal,
    parsedPayload,
    parsedResult,
    childSummary,
  );

  return {
    id,
    jobType,
    pendingOperations: dto.pendingOperations ?? [],
    approvalRequirements: dto.approvalRequirements ?? [],
    previousApprovalCycles: dto.previousApprovalCycles ?? [],
    changeContext: dto.changeContext ?? null,
    resources: dto.resources ?? [],
    operationType,
    status,
    entityType,
    entitySequence: dto.entitySequence ?? dto.EntitySequence ?? null,
    predecessorExecutionQueueItemId: dto.predecessorExecutionQueueItemId ?? dto.PredecessorExecutionQueueItemId ?? null,
    waitingForExecutionQueueItemId: dto.waitingForExecutionQueueItemId ?? dto.WaitingForExecutionQueueItemId ?? null,
    blockingOperationalTask: dto.blockingOperationalTask ?? null,
    waitingForResource: readString(dto.waitingForResource ?? dto.WaitingForResource),
    waitingReasonCode: readString(dto.waitingReasonCode ?? dto.WaitingReasonCode),
    summary,
    payloadJson,
    resultJson,
    availableAt: readString(dto.availableAt ?? dto.AvailableAt),
    createdAt: readString(dto.createdAt ?? dto.CreatedAt),
    startedAt: dto.startedAt ?? dto.StartedAt ?? null,
    finishedAt: dto.finishedAt ?? dto.FinishedAt ?? null,
    progressPercent,
    progressCurrent,
    progressTotal,
    errorMessage: readString(dto.errorMessage ?? dto.ErrorMessage),
    correlationId: readString(dto.correlationId ?? dto.CorrelationId),
    snapshot: mapSnapshot(dto.snapshot ?? dto.Snapshot),
    ...(dto.executor && {
      executor: dto.executor,
      applicationStatus: dto.applicationStatus,
      applicationRowVersion: dto.applicationRowVersion,
      approvalStatus: dto.approvalStatus,
      workerJobId: dto.workerJobId ?? null,
    }),
    workerDispatch: mapWorkerDispatch(dto.workerDispatch ?? dto.WorkerDispatch),
    decisionCapability: mapCapability(dto.decisionCapability ?? dto.DecisionCapability, isAgileExpiration, status),
    waitingResourceReference: mapResourceReference(dto.waitingResourceReference ?? dto.WaitingResourceReference),
    childSummary,
    parsedPayload,
    parsedResult,
    scope,
    isAgileExpiration,
    requiresAcknowledgement: parsedPayload.requiresAcknowledgement,
    isAcknowledged: parsedResult.acknowledged,
    displayTitle,
    displayEntity,
    operationTranslated: actionLabel || translateOperationType(operationType, jobType, entityType, operationLabel),
  };
}

export function mapAccessChangeOperationalPage(dto: AccessChangeOperationalPageDto): AccessChangeOperationalPage {
  const rawItems = dto.items ?? dto.Items ?? [];
  const items = rawItems.map(mapAccessChangeTask);
  const total = readNumber(dto.total ?? dto.Total, items.length);
  const page = readNumber(dto.page ?? dto.Page, 1);
  const pageSize = readNumber(dto.pageSize ?? dto.PageSize, 50);

  const rawTotals = dto.totals ?? dto.Totals;
  const totals = {
    total: readNumber(rawTotals?.total ?? rawTotals?.Total, total),
    initialScopeImpacts: readNumber(rawTotals?.initialScopeImpacts ?? rawTotals?.InitialScopeImpacts, 0),
    pendingApproval: readNumber(rawTotals?.pendingApproval ?? rawTotals?.PendingApproval, 0),
    approvedReady: readNumber(rawTotals?.approvedReady ?? rawTotals?.ApprovedReady, 0),
    runningOrFailed: readNumber(rawTotals?.runningOrFailed ?? rawTotals?.RunningOrFailed, 0),
  };

  return {
    items,
    total,
    page,
    pageSize,
    totals,
  };
}
