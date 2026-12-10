import type { EntityId } from '@/shared/entityId';
import type { GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';

export type OrgTreeSourceType = 'company' | 'organizationUnit';

export interface OrgTreeNodeCountsDto {
  units?: number;
  persons?: number;
  children?: number;
}

export interface OrgTreeNodeDto {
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
  governedOperations?: GovernedOperationSummary[];
  pendingOperations?: GovernedOperationSummary[];
  counts: OrgTreeNodeCountsDto | null;
  children: OrgTreeNodeDto[];
}

export interface OrgTreeResponseDto {
  tree: OrgTreeNodeDto[];
}
