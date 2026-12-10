import type { EntityId } from '@/shared/entityId';
import type { GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';
import type { GovernedModelTaskResult } from '@/shared/governed-operations/governedModelChangeFeedback';

export type PositionCriticality = 'Low' | 'Medium' | 'High' | 'Critical';
export type PositionStatus = 'Active' | 'Inactive' | 'Pending';

export interface PositionLaborRoleLookupItem {
  id: EntityId;
  relationId?: EntityId;
  code: string;
  name: string;
  secondary?: string;
  description?: string;
  status?: string;
  kind?: string;
  deletionPending?: boolean;
  deletionTaskId?: EntityId | null;
  governedOperations?: GovernedOperationSummary[];
}

export interface PositionListItem {
  id: EntityId;
  code: string;
  name: string;
  description: string;
  criticality: string;
  responsiblePersonId?: EntityId | null;
  responsiblePersonName?: string | null;
  status: string;
  deletionPending: boolean;
  deletionTaskId: EntityId | null;
  modelChangePending?: boolean;
  modelChangeTaskId?: EntityId | null;
  governedOperations: GovernedOperationSummary[];
  pendingOperations?: GovernedOperationSummary[];
  isDeleted?: boolean;
  organizationContext?: PositionOrganizationContext;
}

export interface PositionOrganizationContext {
  persons: number;
}

export interface PositionDetail extends PositionListItem {
  governedTask?: GovernedModelTaskResult | null;
  rowVersion: string;
  laborRoles: PositionLaborRoleLookupItem[];
  impactedPeople: number;
  pendingChanges: number;
  relationshipGovernedOperations: GovernedOperationSummary[];
  reconciliationTaskId?: EntityId | null;
}

export interface PositionFormValues {
  code: string;
  name: string;
  description: string;
  criticality: string;
  responsiblePersonId?: EntityId | null;
  responsiblePersonName?: string | null;
  status: string;
  laborRoleIds: EntityId[];
  reason: string;
}
