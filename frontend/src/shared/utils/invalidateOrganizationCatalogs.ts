import type { QueryClient, QueryKey } from '@tanstack/react-query';
import { DOMAIN_QUERIES, ORGANIZATION_CATALOG_QUERY_KEYS } from '../constants/queryKeys';

export type OrganizationCatalog = keyof typeof ORGANIZATION_CATALOG_QUERY_KEYS;
export const ORGANIZATION_POPULATION_CATALOGS: readonly OrganizationCatalog[] = [
  'persons', 'accounts', 'positions', 'laborRoles', 'technicalRoles', 'technicalPermissions', 'agile',
];

export function queryKeyHasPrefix(queryKey: QueryKey, prefix: QueryKey): boolean {
  return prefix.length <= queryKey.length && prefix.every((part, index) => queryKey[index] === part);
}

export function organizationCatalogQueryKeys(catalogs: readonly OrganizationCatalog[]): QueryKey[] {
  if (!catalogs.length) return [];
  const keys: QueryKey[] = [...new Set(catalogs)].map(catalog => ORGANIZATION_CATALOG_QUERY_KEYS[catalog]);
  return [...keys, DOMAIN_QUERIES.organizationTree.keys.countsPrefix];
}

export function isOrganizationCatalogQueryKey(queryKey: QueryKey): boolean {
  return [DOMAIN_QUERIES.organizationTree.keys.countsPrefix, ...Object.values(ORGANIZATION_CATALOG_QUERY_KEYS)]
    .some(prefix => queryKeyHasPrefix(queryKey, prefix));
}

/** Marca scopes inactivos y actualiza sólo tablas y contadores montados. No recarga fichas. */
export async function invalidateOrganizationCatalogs(
  queryClient: QueryClient,
  catalogs: readonly OrganizationCatalog[],
  refetchType: 'active' | 'none' = 'active',
) {
  await Promise.all(organizationCatalogQueryKeys(catalogs).map(queryKey =>
    queryClient.invalidateQueries({ queryKey, refetchType })
  ));
}
