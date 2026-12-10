import type { OrgTreeNode } from './orgTreeTypes';

export function findNodeByKey(tree: readonly OrgTreeNode[], targetKey: string): OrgTreeNode | null {
  for (const node of tree) {
    if (node.key === targetKey) {
      return node;
    }
    if (node.children.length > 0) {
      const found = findNodeByKey(node.children, targetKey);
      if (found) return found;
    }
  }
  return null;
}

export function collectAllExpandableKeys(tree: readonly OrgTreeNode[]): Set<string> {
  const keys = new Set<string>();
  function traverse(nodes: readonly OrgTreeNode[]) {
    for (const node of nodes) {
      if (node.children.length > 0) {
        keys.add(node.key);
        traverse(node.children);
      }
    }
  }
  traverse(tree);
  return keys;
}

export function collectRootExpandableKeys(tree: readonly OrgTreeNode[]): Set<string> {
  const keys = new Set<string>();
  for (const node of tree) {
    if (node.children.length > 0) {
      keys.add(node.key);
    }
  }
  return keys;
}

export function flattenOrgTree(tree: readonly OrgTreeNode[]): OrgTreeNode[] {
  const result: OrgTreeNode[] = [];
  function traverse(nodes: readonly OrgTreeNode[]) {
    for (const node of nodes) {
      result.push(node);
      if (node.children.length > 0) {
        traverse(node.children);
      }
    }
  }
  traverse(tree);
  return result;
}

export function getNodePath(tree: readonly OrgTreeNode[], targetKey: string): OrgTreeNode[] {
  function find(nodes: readonly OrgTreeNode[], currentPath: OrgTreeNode[]): OrgTreeNode[] | null {
    for (const node of nodes) {
      const path = [...currentPath, node];
      if (node.key === targetKey) {
        return path;
      }
      if (node.children.length > 0) {
        const found = find(node.children, path);
        if (found) return found;
      }
    }
    return null;
  }
  return find(tree, []) ?? [];
}
