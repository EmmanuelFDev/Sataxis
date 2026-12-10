import type { PersonAgileRoleAssignmentItem } from '@/features/persons/agile/domain/personAgileAssignment.types';
import { hasActiveGovernedOperationWork } from '@/shared/governed-operations/governedOperationSchema';

type RemovalStatus = Pick<PersonAgileRoleAssignmentItem, 'removalRequestedAt' | 'removalCompletedAt' | 'executionQueueItemStatus'>;

export function agileAssignmentClosedRemovalLabel(item: Partial<RemovalStatus>): string | undefined {
  if (!item.removalRequestedAt || item.removalCompletedAt) return undefined;
  if (item.executionQueueItemStatus === 'Cancelled') return 'Retiro cancelado';
  if (item.executionQueueItemStatus === 'Rejected') return 'Retiro rechazado';
  return undefined;
}

export function agileAssignmentDisplayStatus(
  item: Pick<PersonAgileRoleAssignmentItem, 'status' | 'validFrom' | 'validTo' | 'effectiveValidity'> & Partial<RemovalStatus>,
  now = Date.now(),
): string {
  const closedRemoval = agileAssignmentClosedRemovalLabel(item);
  if (closedRemoval) return closedRemoval;
  if (!['activo', 'active'].includes(item.status.trim().toLowerCase())) return item.status;
  if (item.effectiveValidity === null || item.effectiveValidity?.hasOverlap === false) return 'Sin vigencia efectiva';
  const { validFrom, validTo } = item.effectiveValidity ?? item;
  if (validTo && Date.parse(validTo) <= now) return 'Finalizada';
  if (validFrom && Date.parse(validFrom) > now) return 'Programada';
  return 'Activa';
}

export function agileAssignmentBoundaries(item: PersonAgileRoleAssignmentItem) {
  return [item.validFrom, item.validTo, item.effectiveValidity?.validFrom, item.effectiveValidity?.validTo];
}

export function canEditAgileAssignmentValidity(item: PersonAgileRoleAssignmentItem): boolean {
  return Boolean(item.rowVersion && !item.removalRequestedAt && ['Activo', 'Active', 'Temporal'].includes(item.status)
    && !(item.governedOperations ?? []).some(hasActiveGovernedOperationWork));
}
