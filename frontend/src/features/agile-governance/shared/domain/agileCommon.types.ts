import type { EntityId } from '@/shared/entityId';
import type { GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';

export type AgileStatus = 'Activo' | 'Inactivo';
export type AgileStatusFilter = AgileStatus | 'all';
export type AgileValidityMode = 'Permanente' | 'Temporal';

export interface AgileReasonedFormValues {
  reason: string;
}

export interface AgileValidityFormValues {
  mode: AgileValidityMode;
  validFrom: string;
  validTo: string;
}

export interface AgileEntityReference {
  id: EntityId;
  code: string;
  name: string;
}

export interface AgileStructureSummaryBase {
  id: EntityId;
  code: string;
  name: string;
  parentName: string;
  ownerName: string;
  status: AgileStatus;
  validFrom: string | null;
  validTo: string | null;
  memberCount: number;
  structureRoleConfigurationCount: number;
  pendingChangeCount: number;
  governedOperations: GovernedOperationSummary[];
  pendingOperations?: GovernedOperationSummary[];
}

export interface AgileStructureDetailBase extends AgileStructureSummaryBase {
  rowVersion: string;
}

export interface AgileTableFilters {
  search: string;
  status: AgileStatusFilter;
  page: number;
  pageSize: number;
  sortBy?: string;
  sortDir?: 'asc' | 'desc';
}

export interface AgilePatchRequest<TChanges extends object> {
  rowVersion: string;
  changes: Partial<TChanges>;
}
