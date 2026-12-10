import { useMemo } from 'react';
import { useQuery } from '@tanstack/react-query';
import { api } from '@/services/api';
import { loadReferencePages } from '@/services/loadReferencePages';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import type { EntityId } from '@/shared/entityId';
import { queryErrorNotification } from '@/shared/query/queryErrorNotification';
import { governedOperationArrayQueryMeta } from '@/shared/governed-operations/governedOperationQuery';

export interface LaborRoleOptionItem {
  id: EntityId;
  name: string;
  code?: string;
}

export function useLaborRoleOptionsQuery() {
  const query = useQuery({
    queryKey: DOMAIN_QUERIES.laborRoles.keys.select,
    queryFn: ({ signal }) =>
      loadReferencePages((page, pageSize) =>
        api.list<LaborRoleOptionItem>('laborroles', page, pageSize, undefined, {
          sortBy: 'name',
          sortDir: 'asc',
        }, signal), signal
      ),
    ...DOMAIN_QUERIES.laborRoles.select,
    meta: {
      ...governedOperationArrayQueryMeta<LaborRoleOptionItem>('LaborRole'),
      ...queryErrorNotification('No se pudieron cargar los roles laborales'),
    },
  });

  const laborRoleMap = useMemo(
    () => new Map((query.data ?? []).map((role) => [String(role.id), role])),
    [query.data],
  );

  return {
    laborRoles: query.data ?? [],
    laborRoleMap,
    isLoading: query.isLoading,
    error: query.error,
    refetch: query.refetch,
  };
}

export default useLaborRoleOptionsQuery;
