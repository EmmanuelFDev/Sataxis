import { useMemo } from 'react';
import { useQuery } from '@tanstack/react-query';
import { getTechnicalAccessCatalogItemsByIds } from '@/features/catalog/technicalAccessRepository';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import type { AccessGovernancePolicy } from '../domain/accessGovernancePolicyModel';

export function useAccessGovernancePolicyTechnicalScopeMaps(
  policies: readonly AccessGovernancePolicy[],
) {
  const roleIds = useMemo(
    () => [...new Set(policies.map(policy => policy.technicalRoleId).filter((id): id is string => Boolean(id)))].sort(),
    [policies],
  );
  const permissionIds = useMemo(
    () => [...new Set(policies.map(policy => policy.technicalPermissionId).filter((id): id is string => Boolean(id)))].sort(),
    [policies],
  );

  const rolesQuery = useQuery({
    ...DOMAIN_QUERIES.technicalRoles.select,
    queryKey: [...DOMAIN_QUERIES.technicalRoles.keys.select, 'access-governance-policy-page', roleIds.join(',')],
    queryFn: ({ signal }) => getTechnicalAccessCatalogItemsByIds('technicalroles', roleIds, signal),
    enabled: roleIds.length > 0,
  });
  const permissionsQuery = useQuery({
    ...DOMAIN_QUERIES.technicalPermissions.select,
    queryKey: [...DOMAIN_QUERIES.technicalPermissions.keys.select, 'access-governance-policy-page', permissionIds.join(',')],
    queryFn: ({ signal }) => getTechnicalAccessCatalogItemsByIds('technicalpermissions', permissionIds, signal),
    enabled: permissionIds.length > 0,
  });

  return {
    roleMap: useMemo(
      () => new Map((rolesQuery.data ?? []).map(item => [item.id, item])),
      [rolesQuery.data],
    ),
    permissionMap: useMemo(
      () => new Map((permissionsQuery.data ?? []).map(item => [item.id, item])),
      [permissionsQuery.data],
    ),
  };
}
