import { useCallback, useEffect, useRef, useState } from 'react';
import { collectAllExpandableKeys, collectRootExpandableKeys, getNodePath } from '../domain/orgTreeTraversal';
import type { OrgTreeNode } from '../domain/orgTreeTypes';

export function useOrgTreeExpansion(
  tree: readonly OrgTreeNode[],
  ancestorKeysFromSearch: ReadonlySet<string>,
  searchQuery: string,
  selectedNodeKey: string | null,
) {
  const [expandedRowIds, setExpandedRowIds] = useState<ReadonlySet<string | number>>(() => new Set<string>());
  const initializedTreeRef = useRef(false);
  const snapshotBeforeSearchRef = useRef<ReadonlySet<string | number> | null>(null);

  // Inicialización: cuando el árbol carga por primera vez, expandir raíces
  useEffect(() => {
    if (!initializedTreeRef.current && tree.length > 0) {
      initializedTreeRef.current = true;
      const rootKeys = collectRootExpandableKeys(tree);
      setExpandedRowIds(rootKeys);
    }
  }, [tree]);

  // Manejo de búsqueda: snapshot y auto-expansión de ancestros
  useEffect(() => {
    const isSearching = Boolean(searchQuery.trim());
    if (isSearching) {
      if (snapshotBeforeSearchRef.current === null) {
        snapshotBeforeSearchRef.current = expandedRowIds;
      }
      setExpandedRowIds((prev) => {
        const next = new Set(prev);
        for (const key of ancestorKeysFromSearch) {
          next.add(key);
        }
        return next;
      });
    } else {
      if (snapshotBeforeSearchRef.current !== null) {
        setExpandedRowIds(snapshotBeforeSearchRef.current);
        snapshotBeforeSearchRef.current = null;
      }
    }
  }, [searchQuery, ancestorKeysFromSearch]);

  useEffect(() => {
    if (!selectedNodeKey || tree.length === 0) return;
    const ancestorKeys = getNodePath(tree, selectedNodeKey)
      .slice(0, -1)
      .map(node => node.key);
    if (ancestorKeys.length === 0) return;
    setExpandedRowIds(previous => {
      const next = new Set(previous);
      let changed = false;
      for (const key of ancestorKeys) {
        if (next.has(key)) continue;
        next.add(key);
        changed = true;
      }
      return changed ? next : previous;
    });
  }, [selectedNodeKey, tree]);

  const setInitialView = useCallback(() => {
    const rootKeys = collectRootExpandableKeys(tree);
    setExpandedRowIds(rootKeys);
  }, [tree]);

  const expandAll = useCallback(() => {
    const allKeys = collectAllExpandableKeys(tree);
    setExpandedRowIds(allKeys);
  }, [tree]);

  const collapseAll = useCallback(() => {
    setExpandedRowIds(new Set<string>());
  }, []);

  const toggleRow = useCallback((key: string | number) => {
    setExpandedRowIds((prev) => {
      const next = new Set(prev);
      const strKey = String(key);
      if (next.has(strKey)) {
        next.delete(strKey);
      } else {
        next.add(strKey);
      }
      return next;
    });
  }, []);

  return {
    expandedRowIds,
    setExpandedRowIds,
    setInitialView,
    expandAll,
    collapseAll,
    toggleRow,
  };
}
