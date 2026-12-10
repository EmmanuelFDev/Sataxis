import type { EntityId } from '@/shared/entityId';
import type {
  PersonAgileRoleAssignmentDraft,
} from './personAgileAssignment.types';
import type { AgileStructureKind } from '@/features/agile-governance/shared/domain/agileStructureKind';

export function overlapsRequestedValidity(
  assignment: { validFrom?: string | null; validTo?: string | null },
  requestedFrom: string,
  requestedTo: string,
): boolean {
  const from = assignment.validFrom ? Date.parse(assignment.validFrom) : -Infinity;
  const to = assignment.validTo ? Date.parse(assignment.validTo) : Infinity;
  const requestedStart = requestedFrom ? Date.parse(requestedFrom) : -Infinity;
  const requestedEnd = requestedTo ? Date.parse(requestedTo) : Infinity;
  return to > requestedStart && from < requestedEnd;
}

export function isCurrentAssignment(status?: string | null): boolean {
  const normalized = (status ?? '').trim().toLowerCase();
  return (
    normalized !== 'removido' &&
    normalized !== 'removed' &&
    normalized !== 'cancelado' &&
    normalized !== 'cancelled' &&
    normalized !== 'inactive'
  );
}

export interface HasAgileAssignmentConflictParams {
  existingAssignments: PersonAgileRoleAssignmentDraft[];
  structureType: AgileStructureKind;
  structureId: EntityId;
  agileRoleId: EntityId;
  requestedFrom: string;
  requestedTo: string;
  allowMultiple: boolean;
}

export function hasAgileAssignmentConflict({
  existingAssignments,
  structureType,
  structureId,
  agileRoleId,
  requestedFrom,
  requestedTo,
  allowMultiple,
}: HasAgileAssignmentConflictParams): boolean {
  return existingAssignments.some(
    (item) =>
      isCurrentAssignment(item.status) &&
      item.structureType === structureType &&
      String(item.structureId) === String(structureId) &&
      (!allowMultiple || String(item.agileRoleId) === String(agileRoleId)) &&
      overlapsRequestedValidity(item, requestedFrom, requestedTo),
  );
}
