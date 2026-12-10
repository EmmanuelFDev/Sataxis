import { useMemo } from 'react';
import { useQuery } from '@tanstack/react-query';
import { api } from '@/services/api';
import { loadReferencePages } from '@/services/loadReferencePages';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import type { EntityId } from '@/shared/entityId';
import { queryErrorNotification } from '@/shared/query/queryErrorNotification';
import { governedOperationArrayQueryMeta } from '@/shared/governed-operations/governedOperationQuery';

export interface OrganizationUnitOptionItem {
  id: EntityId;
  name: string;
  code?: string;
}

export function useOrganizationUnitOptionsQuery() {
  const query = useQuery({
    queryKey: DOMAIN_QUERIES.organizationUnits.keys.select,
    queryFn: ({ signal }) =>
      loadReferencePages((page, pageSize) =>
        api.list<OrganizationUnitOptionItem>('organizationunits', page, pageSize, undefined, {
          sortBy: 'name',
          sortDir: 'asc',
        }, signal), signal
      ),
    ...DOMAIN_QUERIES.organizationUnits.select,
    meta: {
      ...governedOperationArrayQueryMeta<OrganizationUnitOptionItem>('OrganizationUnit'),
      ...queryErrorNotification('No se pudieron cargar las unidades organizativas'),
    },
  });

  const organizationUnitMap = useMemo(
    () => new Map((query.data ?? []).map((unit) => [String(unit.id), unit])),
    [query.data],
  );

  return {
    organizationUnits: query.data ?? [],
    organizationUnitMap,
    isLoading: query.isLoading,
    error: query.error,
    refetch: query.refetch,
  };
}

export default useOrganizationUnitOptionsQuery;
