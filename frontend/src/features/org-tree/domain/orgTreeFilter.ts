import type { OrgTreeNode } from './orgTreeTypes';
import { normalizeSearchText } from '@/shared/utils/textSearch';

export type OrgTreeStatusFilter = 'all' | 'Active' | 'Inactive';

export interface OrgTreeFilterResult {
  filteredTree: OrgTreeNode[];
  matchingKeys: Set<string>;
  ancestorKeys: Set<string>;
}

function matchesQuery(node: OrgTreeNode, normalizedQuery: string): boolean {
  return (
    normalizeSearchText(node.name).includes(normalizedQuery) ||
    normalizeSearchText(node.code).includes(normalizedQuery) ||
    normalizeSearchText(node.type).includes(normalizedQuery) ||
    normalizeSearchText(node.label).includes(normalizedQuery)
  );
}

function matchesStatus(node: OrgTreeNode, statusFilter: OrgTreeStatusFilter): boolean {
  if (statusFilter === 'all') return true;
  const nodeStatus = (node.status || '').toLowerCase();
  const filter = statusFilter.toLowerCase();
  if (filter === 'active') {
    return nodeStatus === 'active' || nodeStatus === 'activo';
  }
  if (filter === 'inactive') {
    return nodeStatus === 'inactive' || nodeStatus === 'inactivo';
  }
  return nodeStatus === filter;
}

export function filterOrgTree(
  tree: readonly OrgTreeNode[],
  rawQuery: string,
  statusFilter: OrgTreeStatusFilter = 'all'
): OrgTreeFilterResult {
  const query = normalizeSearchText(rawQuery);
  if (!query && statusFilter === 'all') {
    return {
      filteredTree: [...tree],
      matchingKeys: new Set<string>(),
      ancestorKeys: new Set<string>(),
    };
  }

  const matchingKeys = new Set<string>();
  const ancestorKeys = new Set<string>();

  function filterNode(node: OrgTreeNode): OrgTreeNode | null {
    const matchesQ = !query || matchesQuery(node, query);
    const matchesS = matchesStatus(node, statusFilter);
    const isDirectMatch = matchesQ && matchesS;

    if (isDirectMatch) {
      matchingKeys.add(node.key);
    }

    const filteredChildren: OrgTreeNode[] = [];
    for (const child of node.children) {
      const filteredChild = filterNode(child);
      if (filteredChild) {
        filteredChildren.push(filteredChild);
      }
    }

    if (isDirectMatch || filteredChildren.length > 0) {
      if (filteredChildren.length > 0 && query) {
        ancestorKeys.add(node.key);
      }
      return {
        ...node,
        children: filteredChildren,
      };
    }

    return null;
  }

  const filteredTree: OrgTreeNode[] = [];
  for (const root of tree) {
    const filteredRoot = filterNode(root);
    if (filteredRoot) {
      filteredTree.push(filteredRoot);
    }
  }

  return {
    filteredTree,
    matchingKeys,
    ancestorKeys,
  };
}
