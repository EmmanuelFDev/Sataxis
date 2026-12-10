import { useCallback, useEffect, useMemo, useState } from 'react';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useCatalogEntityNavigation } from '@/shared/hooks/useCatalogEntityNavigation';
import { useTableQueryRefresh } from '@/shared/hooks/useTableQueryRefresh';
import { filterOrgTree, type OrgTreeStatusFilter } from '../domain/orgTreeFilter';
import { findNodeByKey } from '../domain/orgTreeTraversal';
import type { OrgTreeNode } from '../domain/orgTreeTypes';
import { useOrgTreeExpansion } from './useOrgTreeExpansion';
import { useOrgTreeQuery } from './queries/useOrgTreeQuery';

export function useOrgTreeExplorer() {
  const { tree, isLoading, isError, error, refetch } = useOrgTreeQuery();
  const [searchQuery, setSearchQuery] = useState('');
  const [statusFilter, setStatusFilter] = useState<OrgTreeStatusFilter>('all');
  const {
    navigation,
    selectEntity: selectNode,
    clearSelection: clearNodeSelection,
  } = useCatalogEntityNavigation('orgTreeNodeId');
  const { refresh, refreshing } = useTableQueryRefresh({
    queryKeys: [DOMAIN_QUERIES.organizationTree.keys.tree],
  });

  const filterResult = useMemo(() => {
    return filterOrgTree(tree, searchQuery, statusFilter);
  }, [tree, searchQuery, statusFilter]);

  const expansion = useOrgTreeExpansion(
    tree,
    filterResult.ancestorKeys,
    searchQuery,
    navigation.id ? String(navigation.id) : null,
  );

  const selectedNode = useMemo(
    () => navigation.id ? findNodeByKey(tree, String(navigation.id)) : null,
    [navigation.id, tree],
  );
  const setSelectedNode = useCallback((node: OrgTreeNode | null) => {
    if (node) {
      selectNode(node.key, 'view');
      return;
    }
    clearNodeSelection();
  }, [clearNodeSelection, selectNode]);

  useEffect(() => {
    if (isLoading || !navigation.id || selectedNode) return;
    clearNodeSelection();
  }, [clearNodeSelection, isLoading, navigation.id, selectedNode]);

  return {
    rawTree: tree,
    filteredTree: filterResult.filteredTree,
    matchingKeys: filterResult.matchingKeys,
    isLoading: isLoading || refreshing,
    isError,
    error,
    refetch,
    refresh,
    refreshing,
    searchQuery,
    setSearchQuery,
    statusFilter,
    setStatusFilter,
    selectedNode,
    setSelectedNode,
    ...expansion,
  };
}
