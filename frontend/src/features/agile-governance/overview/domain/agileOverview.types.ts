import type { EntityId } from '@/shared/entityId';
import type { GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';
import type { AgileStructureKind } from '../../shared/domain/agileStructureKind';
import type { AgileStatus } from '../../shared/domain/agileCommon.types';

export interface AgileOverviewNode {
  key: string;
  id: EntityId;
  kind: AgileStructureKind;
  code: string;
  name: string;
  parentKey: string;
  ownerName: string;
  status: AgileStatus;
  members: number;
  structureRoleConfigurationCount: number;
  pendingChanges: number;
  governedOperations: GovernedOperationSummary[];
  pendingOperations?: GovernedOperationSummary[];
  children?: AgileOverviewNode[];
}

export interface AgileOverviewData {
  nodes: AgileOverviewNode[];
  page: number;
  pageSize: number;
  total: number;
  activeStructures: number;
  assignedPeople: number;
  structureRoleConfigurationCount: number;
  pendingChanges: number;
  unexpectedPermissions: number;
  soDConflicts: number;
}
