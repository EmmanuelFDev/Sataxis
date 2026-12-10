import type { GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';
import { hasActiveGovernedOperationWork } from '@/shared/governed-operations/governedOperationSchema';
import { agileAssignmentClosedRemovalLabel } from '@/features/agile-governance/assignments/domain/agileAssignmentDisplayStatus';

export type TemporalRelationBucket = 'current' | 'scheduled' | 'history';

const CLOSED_STATUSES = new Set([
  'removido',
  'removed',
  'cancelado',
  'cancelled',
  'inactive',
  'inactivo',
  'inactiva',
  'finalizada',
  'finalizado',
  'vencida',
  'vencido',
  'expired',
  'closed',
  'cerrado',
  'cerrada',
]);

function isClosedStatus(status?: string | null): boolean {
  return CLOSED_STATUSES.has((status ?? '').trim().toLowerCase());
}

export interface AgileAssignmentTemporalInput {
  status?: string | null;
  validFrom?: string | null;
  validTo?: string | null;
  effectiveValidity?: {
    hasOverlap?: boolean;
    validFrom?: string | null;
    validTo?: string | null;
  } | null;
  removalRequestedAt?: string | null;
  removalCompletedAt?: string | null;
  executionQueueItemStatus?: string | null;
  governedOperations?: readonly GovernedOperationSummary[] | null;
}

export interface AgileRoleConfigurationTemporalInput {
  status?: string | null;
  validFrom?: string | null;
  validTo?: string | null;
  governedOperations?: readonly GovernedOperationSummary[] | null;
}

export interface AdditionalLaborRoleTemporalInput {
  normalizedStatus?: string | null;
  validFrom?: string | null;
  validTo?: string | null;
  deletionPending?: boolean;
  deletionTaskId?: string | number | null;
  governedOperations?: readonly GovernedOperationSummary[] | null;
}

export function classifyAgileAssignmentBucket(
  item: AgileAssignmentTemporalInput,
  now = Date.now(),
): TemporalRelationBucket {
  const activeWork = (item.governedOperations ?? []).some(hasActiveGovernedOperationWork);
  const deletionPending = Boolean(
    item.removalRequestedAt
    && !item.removalCompletedAt
    && !agileAssignmentClosedRemovalLabel({
      removalRequestedAt: item.removalRequestedAt,
      removalCompletedAt: item.removalCompletedAt,
      executionQueueItemStatus: item.executionQueueItemStatus ?? undefined,
    }),
  );
  if (activeWork || deletionPending) {
    return 'current';
  }

  if (isClosedStatus(item.status)) {
    return 'history';
  }

  if (item.effectiveValidity === null || item.effectiveValidity?.hasOverlap === false) {
    return 'history';
  }

  const range = item.effectiveValidity ?? item;
  if (range.validTo) {
    const end = Date.parse(range.validTo);
    if (Number.isFinite(end) && end <= now) {
      return 'history';
    }
  }

  if (range.validFrom) {
    const start = Date.parse(range.validFrom);
    if (Number.isFinite(start) && start > now) {
      return 'scheduled';
    }
  }

  return 'current';
}

export function classifyAgileRoleConfigurationBucket(
  item: AgileRoleConfigurationTemporalInput,
  now = Date.now(),
): TemporalRelationBucket {
  if ((item.governedOperations ?? []).some(hasActiveGovernedOperationWork)) {
    return 'current';
  }

  if (isClosedStatus(item.status)) {
    return 'history';
  }

  if (item.validTo) {
    const end = Date.parse(item.validTo);
    if (Number.isFinite(end) && end <= now) {
      return 'history';
    }
  }

  if (item.validFrom) {
    const start = Date.parse(item.validFrom);
    if (Number.isFinite(start) && start > now) {
      return 'scheduled';
    }
  }

  return 'current';
}

export function classifyAdditionalLaborRoleBucket(
  item: AdditionalLaborRoleTemporalInput,
  now = Date.now(),
): TemporalRelationBucket {
  if (
    item.deletionPending
    || item.deletionTaskId
    || (item.governedOperations ?? []).some(hasActiveGovernedOperationWork)
  ) {
    return 'current';
  }

  if (item.normalizedStatus === 'Closed') {
    return 'history';
  }

  if (item.validTo) {
    const end = Date.parse(item.validTo);
    if (Number.isFinite(end) && end <= now) {
      return 'history';
    }
  }

  if (item.validFrom) {
    const start = Date.parse(item.validFrom);
    if (Number.isFinite(start) && start > now) {
      return 'scheduled';
    }
  }

  return 'current';
}

export function partitionTemporalRelations<T>(
  items: readonly T[],
  classifier: (item: T) => TemporalRelationBucket,
): Record<TemporalRelationBucket, T[]> {
  const current: T[] = [];
  const scheduled: T[] = [];
  const history: T[] = [];

  for (const item of items) {
    const bucket = classifier(item);
    if (bucket === 'current') current.push(item);
    else if (bucket === 'scheduled') scheduled.push(item);
    else history.push(item);
  }

  return { current, scheduled, history };
}
