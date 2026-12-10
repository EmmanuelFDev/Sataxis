import type { AgileOverviewNode } from './agileOverview.types';

export function buildAgileOverviewTree(nodes: readonly AgileOverviewNode[]): AgileOverviewNode[] {
  const keys = new Set(nodes.map(node => node.key));
  const children = new Map<string, AgileOverviewNode[]>();
  for (const node of nodes) {
    if (!node.parentKey) continue;
    const siblings = children.get(node.parentKey) ?? [];
    siblings.push(node);
    children.set(node.parentKey, siblings);
  }
  const attach = (node: AgileOverviewNode): AgileOverviewNode => ({
    ...node,
    children: (children.get(node.key) ?? []).map(attach),
  });
  return nodes
    .filter(node => !node.parentKey || !keys.has(node.parentKey))
    .map(attach);
}

export function getAgileOverviewNodePath(
  tree: readonly AgileOverviewNode[],
  targetKey: string,
): AgileOverviewNode[] {
  for (const node of tree) {
    if (node.key === targetKey) return [node];
    const childPath = getAgileOverviewNodePath(node.children ?? [], targetKey);
    if (childPath.length > 0) return [node, ...childPath];
  }
  return [];
}
