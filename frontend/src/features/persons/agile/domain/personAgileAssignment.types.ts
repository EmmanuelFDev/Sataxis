import type { Selection as ExclusionSelection } from '@/features/persons/access-exclusions/exclusions';
import type { LogicalAccountRequirementDecision } from '@/shared/governed-operations/logicalAccountRequirement';
import type { EntityId } from '@/shared/entityId';
import type { GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';
import type { AgileEntityReference } from '@/features/agile-governance/shared/domain/agileCommon.types';
import type { AgileStructureKind } from '@/features/agile-governance/shared/domain/agileStructureKind';

export interface AgileValidityPeriod {
  validFrom: string | null;
  validTo: string | null;
  hasOverlap: boolean;
}

export interface PersonAgileRoleAssignmentDraft {
  exclusions?: ExclusionSelection;
  clientId: string;
  id?: EntityId;
  rowVersion?: string;
  structureType: AgileStructureKind;
  structureId: EntityId;
  structureCode: string;
  structureName: string;
  agileRoleId: EntityId;
  agileRoleCode: string;
  agileRoleName: string;
  assignmentMode: string;
  validFrom: string;
  validTo: string;
  status?: string;
  executionQueueItemId?: EntityId | null;
  executionQueueItemStatus?: string;
  governedOperations?: GovernedOperationSummary[];
}

export interface PersonAgileRoleAssignmentItem {
  id: EntityId;
  rowVersion: string;
  personId: EntityId;
  personName: string;
  employeeNumber: string;
  email: string;
  positionName: string;
  organizationUnitName: string;
  assignmentMode: string;
  structureType: AgileStructureKind;
  structureId: EntityId;
  structureName: string;
  agileRoleId: EntityId;
  agileRoleCode: string;
  agileRoleName: string;
  validFrom?: string | null;
  validTo?: string | null;
  effectiveValidity?: AgileValidityPeriod | null;
  removalRequestedAt?: string | null;
  removalCompletedAt?: string | null;
  removalFailedAt?: string | null;
  removalReason: string;
  removalFailure: string;
  status: string;
  derivedTechnicalPermissionCount: number;
  unexpectedTechnicalPermissionCount: number;
  soDConflictCount: number;
  executionQueueItemId?: EntityId | null;
  executionQueueItemStatus: string;
  requiredApprovalCount: number;
  governedOperations: GovernedOperationSummary[];
}

export interface PersonAgileAssignmentInput {
  exclusions?: ExclusionSelection;
  kind: AgileStructureKind;
  structure: AgileEntityReference;
  role: AgileEntityReference;
  assignmentMode: string;
  validFrom?: string;
  validTo?: string;
  reason?: string;
  logicalAccountDecisions?: LogicalAccountRequirementDecision[];
}

export interface CreatePersonAgileRoleAssignmentPayload {
  exclusions?: ExclusionSelection;
  personId: EntityId;
  structureType: AgileStructureKind;
  structureId: EntityId;
  agileRoleId: EntityId;
  assignmentMode: string;
  validFrom?: string | null;
  validTo?: string | null;
  reason?: string;
  logicalAccountDecisions?: LogicalAccountRequirementDecision[];
}
