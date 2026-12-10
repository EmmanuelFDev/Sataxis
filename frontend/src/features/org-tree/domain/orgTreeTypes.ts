import type { EntityId } from '@/shared/entityId';
import type { OrgTreeSourceType } from '../api/orgTreeContracts';
import type { GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';

export type { OrgTreeSourceType };

export interface OrgTreeNode {
  key: string;
  id: EntityId;
  parentKey: string | null;
  sourceType: OrgTreeSourceType;
  type: string;
  typeCode: string | null;
  code: string;
  name: string;
  label: string;
  status: string;
  governedOperations: GovernedOperationSummary[];
  pendingOperations?: GovernedOperationSummary[];
  personCount: number;
  childCount: number;
  children: OrgTreeNode[];
}
