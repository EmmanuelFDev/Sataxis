import { useQuery } from '@tanstack/react-query';
import { DOMAIN_QUERIES, SELECTOR_REFRESH_OPTIONS } from '@/shared/constants/queryKeys';
import { getTechnicalAccessCatalogItemsByIds } from './technicalAccessRepository';
import type { TechnicalAccessItem, TechnicalAccessKind } from './technicalAccessTypes';

const firstItem = (items: TechnicalAccessItem[]) => items[0];

export function useTechnicalAccessSelectedItem(kind: TechnicalAccessKind, id: string) {
  const domain = kind === 'technicalroles' ? DOMAIN_QUERIES.technicalRoles : DOMAIN_QUERIES.technicalPermissions;
  return useQuery({
    ...SELECTOR_REFRESH_OPTIONS,
    ...domain.item,
    queryKey: [...domain.keys.select, 'selected', id],
    queryFn: ({ signal }) => getTechnicalAccessCatalogItemsByIds(kind, [id], signal),
    select: firstItem,
    enabled: Boolean(id),
  });
}
