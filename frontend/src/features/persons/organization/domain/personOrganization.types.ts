import type { AccessChangeTask } from '@/features/access-change-tasks/domain/accessChangeTask.types';
import type { EntityId } from '@/shared/entityId';
import type { GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';

export type AssignmentNormalizedStatus = 'Current' | 'Scheduled' | 'Closed' | 'Cancelled' | 'Unknown';

export interface PolicyAccessReconciliationResult {
  generatedTasks: number;
  message?: string;
  status?: string;
}

export interface AccessImpactResult {
  success: boolean;
  message: string;
  operations?: any[];
  details?: Record<string, any>;
  reconciliation?: PolicyAccessReconciliationResult | null;
  modelChangeTask?: AccessChangeTask | null;
}

export interface PersonOrganizationalAssignment {
  id: EntityId;
  rowVersion?: string;
  organizationUnitPositionId: EntityId;
  organizationUnitId: EntityId;
  organizationUnitName?: string;
  organizationUnitCode?: string;
  positionId: EntityId;
  positionName?: string;
  positionCode?: string;
  isPrimary: boolean;
  validFrom?: string;
  validTo?: string | null;
  status?: string;
  normalizedStatus: AssignmentNormalizedStatus;
  statusLabel: string;
  assignmentSource?: string;
  closureReason?: string | null;
  isHistorical: boolean;
  deletionTaskId?: string | null;
  deletionPending?: boolean;
  governedOperations: GovernedOperationSummary[];
}

export type PersonOrganizationalAssignmentDetail = PersonOrganizationalAssignment;

export interface PersonOrganizationalMovement {
  returnIssue?: string;
  id: string;
  sourceAssignmentId: string;
  targetAssignmentId: string;
  returnAssignmentId: string | null;
  sourceName: string;
  targetName: string;
  startAt: string;
  returnAt: string | null;
  rowVersion: string;
  canCancel: boolean;
  canCompensate: boolean;
  cancelledAt: string | null;
  compensatedAt: string | null;
  effectiveReturnAt?: string | null;
  canCancelReturn?: boolean;
  isCurrent?: boolean;
  hasReturned: boolean;
  returnCancelledByClosure?: boolean;
  taskId: string;
}
