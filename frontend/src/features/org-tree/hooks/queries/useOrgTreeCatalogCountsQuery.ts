import { useQuery } from '@tanstack/react-query';
import { api } from '@/services/api';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { combineGovernedOperationQueryMeta, governedOperationDependencyRefreshQueryMeta, governedOperationRefreshQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import type { OrgTreeNode } from '../../domain/orgTreeTypes';
import { orgTreeDetailCountsSchema, type OrgTreeDetailCountsDto } from '../../api/orgTreeDetailSchemas';
export function useOrgTreeCatalogCountsQuery(node: OrgTreeNode | null, includeDescendants: boolean, access: readonly boolean[]) {
  return useQuery<OrgTreeDetailCountsDto>({ ...DOMAIN_QUERIES.organizationTree.detail,
    queryKey: [...DOMAIN_QUERIES.organizationTree.keys.counts(node?.sourceType ?? null, node?.id ?? null, includeDescendants), access],
    enabled: Boolean(node),
    meta: combineGovernedOperationQueryMeta(
      governedOperationDependencyRefreshQueryMeta('Person', 'PersonOrganizationalAssignment', 'PersonAdditionalLaborRoleAssignment',
        'PersonAgileRoleAssignment', 'OrganizationUnitPosition', 'PositionLaborRole', 'OrganizationUnitPositionLaborRole', 'Account'),
      governedOperationRefreshQueryMeta<OrgTreeDetailCountsDto, OrgTreeNode>(
      [node?.sourceType === 'company' ? 'Company' : 'OrganizationUnit'],
      () => node ? [node] : [],
      'item',
      ),
    ),
    refetchOnMount: 'always',
    queryFn: async ({ signal }) => {
      const params = new URLSearchParams({ 'filter.organizationScopeType': node!.sourceType, 'filter.organizationScopeId': node!.id });
      params.set('filter.organizationScopeIncludeDescendants', String(includeDescendants));
      return orgTreeDetailCountsSchema.parse(await api.raw<unknown>(`/api/organizationtree/counts?${params}`, { signal }));
    },
  });
}
