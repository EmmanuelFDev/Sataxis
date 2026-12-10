import type { EntityId } from '@/shared/entityId';
import type { GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';
import type { TechnicalAccessItem } from '@/features/catalog/technicalAccessTypes';
import type { AgileStatus, AgileValidityFormValues } from '../../shared/domain/agileCommon.types';

export interface AgileRoleSummary {
  id: EntityId;
  code: string;
  name: string;
  description: string;
  status: AgileStatus;
  validFrom: string | null;
  validTo: string | null;
  technicalRoleCount: number;
  technicalPermissionCount: number;
  structureConfigurationCount: number;
  assignedPeople: number;
  pendingChangeCount: number;
  governedOperations: GovernedOperationSummary[];
  pendingOperations?: GovernedOperationSummary[];
}

export interface AgileRoleDetail {
  id: EntityId;
  rowVersion: string;
  code: string;
  name: string;
  description: string;
  status: AgileStatus;
  validFrom: string | null;
  validTo: string | null;
  assignmentCount: number;
  technicalRoles: TechnicalAccessItem[];
  technicalPermissions: TechnicalAccessItem[];
  governedOperations: GovernedOperationSummary[];
  pendingOperations?: GovernedOperationSummary[];
}

export interface AgileRoleFormValues {
  code: string;
  name: string;
  description: string;
  status: AgileStatus;
  validity: AgileValidityFormValues;
  reason: string;
}

export interface CreateAgileRoleRequest {
  code: string;
  name: string;
  description: string;
  status: AgileStatus;
  validFrom: string | null;
  validTo: string | null;
  reason: string;
}

export type UpdateAgileRoleValues = Omit<CreateAgileRoleRequest, 'code'>;
