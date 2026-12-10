import type { TechnicalAccessItem } from '@/features/catalog/technicalAccessTypes';
import type { EntityId } from '@/shared/entityId';
import type { GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';
import type { GovernedModelTaskResult } from '@/shared/governed-operations/governedModelChangeFeedback';

export type LaborRoleCriticality = 'Low' | 'Medium' | 'High' | 'Critical';
export type LaborRoleStatus = 'Active' | 'Inactive' | 'Pending';
export type LaborRoleStatusFilter = 'all' | 'Active' | 'Inactive';

export interface LaborRoleBase {
  id: EntityId;
  code: string;
  name: string;
  description: string;
  criticality: string;
  status: string;
}

export interface LaborRoleListItem extends LaborRoleBase {
  organizationSource?: string;
  deletionPending: boolean;
  deletionTaskId: EntityId | null;
  modelChangePending: boolean;
  modelChangeTaskId: EntityId | null;
  governedOperations: GovernedOperationSummary[];
  pendingOperations?: GovernedOperationSummary[];
  isDeleted?: boolean;
  createdAt?: string | null;
  updatedAt?: string | null;
}

export interface LaborRoleDetail extends LaborRoleBase {
  governedTask?: GovernedModelTaskResult | null;
  rowVersion: string;
  technicalRoles: TechnicalAccessItem[];
  technicalPermissions: TechnicalAccessItem[];
  deletionPending: boolean;
  deletionTaskId: EntityId | null;
  modelChangePending: boolean;
  modelChangeTaskId: EntityId | null;
  governedOperations: GovernedOperationSummary[];
  pendingOperations?: GovernedOperationSummary[];
  technicalRoleRemovalPendingIds: EntityId[];
  technicalPermissionRemovalPendingIds: EntityId[];
}

export interface LaborRoleFormValues {
  code: string;
  name: string;
  description: string;
  criticality: string;
  status: string;
  technicalRoleIds: EntityId[];
  technicalPermissionIds: EntityId[];
  reason: string;
}

export function emptyLaborRoleFormValues(): LaborRoleFormValues {
  return {
    code: '',
    name: '',
    description: '',
    criticality: 'Medium',
    status: 'Active',
    technicalRoleIds: [],
    technicalPermissionIds: [],
    reason: '',
  };
}
