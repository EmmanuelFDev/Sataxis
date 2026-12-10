import { useMemo } from 'react';
import { useQuery } from '@tanstack/react-query';
import { api } from '@/services/api';
import { loadReferencePages } from '@/services/loadReferencePages';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import type { EntityId } from '@/shared/entityId';
import { queryErrorNotification } from '@/shared/query/queryErrorNotification';
import { useResourcePermission } from '@/features/auth/AuthContext';

export interface CompanyOptionItem {
  id: EntityId;
  name: string;
  code?: string;
}

export function useCompanyOptionsQuery() {
  const canRead = useResourcePermission('Company.Read');
  const query = useQuery({
    queryKey: DOMAIN_QUERIES.companies.keys.select,
    queryFn: ({ signal }) => loadReferencePages((page, pageSize) =>
      api.list<CompanyOptionItem>('companies', page, pageSize, undefined, { sortBy: 'name', sortDir: 'asc' }, signal), signal),
    ...DOMAIN_QUERIES.companies.select,
    enabled: canRead,
    meta: queryErrorNotification('No se pudieron cargar las empresas'),
  });

  const companyMap = useMemo(
    () => new Map((canRead ? query.data ?? [] : []).map((company) => [company.id, company])),
    [canRead, query.data]
  );

  return {
    companies: canRead ? query.data ?? [] : [],
    canRead,
    companyMap,
    isLoading: query.isLoading,
    error: query.error,
    refetch: query.refetch,
  };
}

export default useCompanyOptionsQuery;
