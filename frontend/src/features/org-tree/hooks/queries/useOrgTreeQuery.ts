import { useQuery } from '@tanstack/react-query';
import { DOMAIN_QUERIES, QUERY_KEYS } from '@/shared/constants/queryKeys';
import { orgTreeRepository } from '../../api/orgTreeRepository';
import { mapOrgTreeNodes } from '../../domain/orgTreeMapper';
import type { OrgTreeNode } from '../../domain/orgTreeTypes';
import type { GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';
import {
  governedOperationFallbackInterval,
  governedOperationRefetchOnMount,
} from '@/shared/governed-operations/governedOperationFallback';
import {
  combineGovernedOperationQueryMeta,
  governedOperationCollectionQueryMeta,
  governedOperationRefreshQueryMeta,
} from '@/shared/governed-operations/governedOperationQuery';

function flattenTree(nodes: readonly OrgTreeNode[]): OrgTreeNode[] {
  return nodes.flatMap(node => [node, ...flattenTree(node.children)]);
}

function replaceOrganizationUnitNodes(
  nodes: readonly OrgTreeNode[],
  replacements: ReadonlyMap<string, OrgTreeNode>,
): readonly OrgTreeNode[] {
  let changed = false;
  const next = nodes.map(node => {
    const replacement = node.sourceType === 'organizationUnit'
      ? replacements.get(String(node.id)) ?? node
      : node;
    const children = replaceOrganizationUnitNodes(replacement.children, replacements);
    if (replacement === node && children === node.children) return node;
    changed = true;
    return children === replacement.children ? replacement : { ...replacement, children: [...children] };
  });
  return changed ? next : nodes;
}

function governedOperationsInTree(nodes: readonly OrgTreeNode[]): GovernedOperationSummary[] {
  return nodes.flatMap(node => [
    ...(node.pendingOperations ?? node.governedOperations),
    ...governedOperationsInTree(node.children),
  ]);
}

export function useOrgTreeQuery() {
  const query = useQuery({
    queryKey: QUERY_KEYS.organizationTree.tree,
    queryFn: async ({ signal }) => {
      const dtos = await orgTreeRepository.fetchTree(signal);
      return mapOrgTreeNodes(dtos);
    },
    ...DOMAIN_QUERIES.organizationTree.tree,
    meta: combineGovernedOperationQueryMeta(
      governedOperationCollectionQueryMeta<readonly OrgTreeNode[], OrgTreeNode>(
        'OrganizationUnit',
        nodes => flattenTree(nodes).filter(node => node.sourceType === 'organizationUnit'),
        (nodes, organizationUnits) => replaceOrganizationUnitNodes(
          nodes,
          new Map(organizationUnits.map(node => [String(node.id), node])),
        ),
      ),
      governedOperationRefreshQueryMeta<readonly OrgTreeNode[], OrgTreeNode>(
        ['Company'],
        nodes => flattenTree(nodes).filter(node => node.sourceType === 'company'),
      ),
    ),
    refetchOnMount: (currentQuery) => governedOperationRefetchOnMount(
      governedOperationsInTree(currentQuery.state.data ?? []),
    ),
    refetchInterval: (currentQuery) => governedOperationFallbackInterval(
      governedOperationsInTree(currentQuery.state.data ?? []),
    ),
    refetchIntervalInBackground: false,
  });

  return {
    tree: query.data ?? [],
    isLoading: query.isLoading,
    isError: query.isError,
    error: query.error,
    refetch: query.refetch,
  };
}
