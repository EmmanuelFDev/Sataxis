import { searchByOrganizationUnitId } from '@/features/organization-unit-positions/api/organizationUnitPositionsRepository';
import { api } from '@/services/api';
import { loadReferencePages } from '@/services/loadReferencePages';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import type { EntityId } from '@/shared/entityId';
import { queryErrorNotification } from '@/shared/query/queryErrorNotification';
import { governedOperationArrayQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import { useQuery } from '@tanstack/react-query';
import { useMemo } from 'react';

export interface PositionOptionItem {
  id: EntityId;
  name: string;
  code?: string;
  organizationUnitPositionId?: string;
}

export function usePositionOptionsQuery(organizationUnitId?: EntityId | string | null) {
  const isFilteredByUnit = Boolean(organizationUnitId);

  const query = useQuery({
    queryKey: isFilteredByUnit
      ? ['organization-unit-positions', 'select', organizationUnitId]
      : DOMAIN_QUERIES.positions.keys.select,
    queryFn: async ({ signal }) => {
      if (isFilteredByUnit) {
        const items = await loadReferencePages(async (page, pageSize) => {
          const result = await searchByOrganizationUnitId(String(organizationUnitId), page, pageSize, undefined, signal);
          return { items: result.items, total: result.totalCount, page, pageSize: Math.min(pageSize, 200) };
        }, signal);
        return items.map((item) => {
          return {
            id: String(item.positionId),
            organizationUnitPositionId: String(item.id),
            name: item.position?.name ?? `Puesto ${item.positionId}`,
            code: item.position?.code,
          };
        });
      }

      return loadReferencePages((page, pageSize) =>
        api.list<PositionOptionItem>('positions', page, pageSize, undefined, {
          sortBy: 'name',
          sortDir: 'asc',
        }, signal), signal
      );
    },
    ...DOMAIN_QUERIES.positions.select,
    meta: {
      ...governedOperationArrayQueryMeta<PositionOptionItem>('Position'),
      ...queryErrorNotification('No se pudieron cargar las posiciones laborales'),
    },
  });

  const positionMap = useMemo(
    () => new Map((query.data ?? []).map((pos) => [String(pos.id), pos])),
    [query.data],
  );

  return {
    positions: query.data ?? [],
    positionMap,
    isLoading: query.isLoading,
    error: query.error,
    refetch: query.refetch,
  };
}

export default usePositionOptionsQuery;
