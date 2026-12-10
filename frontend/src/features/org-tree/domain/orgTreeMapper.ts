import type { OrgTreeNodeDto } from '../api/orgTreeContracts';
import type { OrgTreeNode } from './orgTreeTypes';

export function mapOrgTreeNode(dto: OrgTreeNodeDto): OrgTreeNode {
  const counts = dto.counts;
  const personCount = counts?.persons ?? 0;
  const childCount = dto.sourceType === 'company'
    ? (counts?.units ?? dto.children.length)
    : (counts?.children ?? dto.children.length);

  return {
    key: dto.key,
    id: dto.id,
    parentKey: dto.parentKey,
    sourceType: dto.sourceType,
    type: dto.type,
    typeCode: dto.typeCode,
    code: dto.code,
    name: dto.name,
    label: dto.label,
    status: dto.status,
    governedOperations: dto.governedOperations ?? [],
    pendingOperations: dto.pendingOperations ?? dto.governedOperations ?? [],
    personCount,
    childCount,
    children: dto.children.map(mapOrgTreeNode),
  };
}

export function mapOrgTreeNodes(dtos: OrgTreeNodeDto[]): OrgTreeNode[] {
  return dtos.map(mapOrgTreeNode);
}
