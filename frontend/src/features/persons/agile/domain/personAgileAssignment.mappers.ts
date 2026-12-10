import type { EntityId } from '@/shared/entityId';
import type {
  PersonAgileRoleAssignmentItem,
  PersonAgileRoleAssignmentDraft,
  PersonAgileAssignmentInput,
  CreatePersonAgileRoleAssignmentPayload,
} from './personAgileAssignment.types';

export function toDraft(item: PersonAgileRoleAssignmentItem): PersonAgileRoleAssignmentDraft {
  return {
    clientId: `persisted-agile-${item.id}`,
    id: item.id,
    structureType: item.structureType,
    structureId: item.structureId,
    structureCode: '',
    structureName: item.structureName,
    agileRoleId: item.agileRoleId,
    agileRoleCode: item.agileRoleCode,
    agileRoleName: item.agileRoleName,
    assignmentMode: item.assignmentMode,
    validFrom: item.validFrom ?? '',
    validTo: item.validTo ?? '',
    status: item.status,
    executionQueueItemId: item.executionQueueItemId,
    executionQueueItemStatus: item.executionQueueItemStatus,
  };
}

export function inputToDraft(input: PersonAgileAssignmentInput): PersonAgileRoleAssignmentDraft {
  return {
    clientId: `agile-${Date.now()}-${input.kind}-${input.structure.id}`,
    structureType: input.kind,
    exclusions: input.exclusions,
    structureId: input.structure.id,
    structureCode: input.structure.code || '',
    structureName: input.structure.name,
    agileRoleId: input.role.id,
    agileRoleCode: input.role.code || '',
    agileRoleName: input.role.name,
    assignmentMode: input.assignmentMode,
    validFrom: input.validFrom || '',
    validTo: input.validTo || '',
    status: 'Active',
  };
}

export function inputToCreatePayload(
  personId: EntityId,
  input: PersonAgileAssignmentInput,
  reason = '',
): CreatePersonAgileRoleAssignmentPayload {
  return {
    personId,
    structureType: input.kind,
    exclusions: input.exclusions,
    structureId: input.structure.id,
    agileRoleId: input.role.id,
    assignmentMode: input.assignmentMode,
    validFrom: input.validFrom || null,
    validTo: input.validTo || null,
    reason,
    logicalAccountDecisions: input.logicalAccountDecisions,
  };
}
