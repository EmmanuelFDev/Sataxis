import type { EntityId } from '@/shared/entityId';
import type { GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';
import type { TechnicalAccessItem } from '@/features/catalog/technicalAccessTypes';
import type { AgileStructureKind } from '../../shared/domain/agileStructureKind';
import type {
  AgileEntityReference,
  AgileStatus,
  AgileValidityFormValues,
} from '../../shared/domain/agileCommon.types';

export interface AgileRoleConfigurationSummary {
  id: EntityId;
  rowVersion: string;
  agileRoleId: EntityId;
  agileRoleCode: string;
  agileRoleName: string;
  structureType: AgileStructureKind;
  structureId: EntityId;
  structureName: string;
  validFrom: string | null;
  validTo: string | null;
  status: AgileStatus;
  technicalRoleCount: number;
  technicalPermissionCount: number;
  assignedPeople: number;
  governedOperations: GovernedOperationSummary[];
  pendingOperations?: GovernedOperationSummary[];
}

export interface AgileRoleConfigurationRecord extends AgileRoleConfigurationSummary {
  technicalRoleIds: EntityId[];
  technicalPermissionIds: EntityId[];
}

export interface AgileRoleConfigurationDetail extends AgileRoleConfigurationRecord {
  technicalRoles: TechnicalAccessItem[];
  technicalPermissions: TechnicalAccessItem[];
}

export interface AgileRoleConfigurationFormValues {
  structureType: AgileStructureKind;
  structure: AgileEntityReference | null;
  agileRole: AgileEntityReference | null;
  status: AgileStatus;
  validity: AgileValidityFormValues;
  technicalRoles: TechnicalAccessItem[];
  technicalPermissions: TechnicalAccessItem[];
  reason: string;
}

export interface AgileRoleConfigurationStructureReference extends AgileEntityReference {
  structureType: AgileStructureKind;
}

export interface AgileRoleConfigurationWriteRequest {
  structureType: AgileStructureKind;
  structureId: EntityId;
  agileRoleId: EntityId;
  status: AgileStatus;
  validFrom: string | null;
  validTo: string | null;
  technicalRoleIds: EntityId[];
  technicalPermissionIds: EntityId[];
  reason: string;
}

export type CreateAgileRoleConfigurationRequest = AgileRoleConfigurationWriteRequest;

export type AgileRoleConfigurationEditableFields = Pick<AgileRoleConfigurationWriteRequest,
  'status' | 'validFrom' | 'validTo' | 'technicalRoleIds' | 'technicalPermissionIds'>;
