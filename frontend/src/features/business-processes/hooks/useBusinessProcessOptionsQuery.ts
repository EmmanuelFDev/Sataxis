import { useQuery } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { fetchBusinessProcessOptions } from '../api/businessProcessesRepository';
import { governedOperationArrayQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import type { BusinessProcessItem } from '../types/businessProcess.types';
import { useResourcePermission } from '@/features/auth/AuthContext';

export function useBusinessProcessOptionsQuery() {
  const canRead = useResourcePermission('BusinessProcess.Read');
  const query = useQuery({
    queryKey: DOMAIN_QUERIES.businessProcesses.keys.select,
    queryFn: ({ signal }) => fetchBusinessProcessOptions(undefined, signal),
    ...DOMAIN_QUERIES.businessProcesses.select,
    enabled: canRead,
    meta: governedOperationArrayQueryMeta<BusinessProcessItem>('BusinessProcess'),
  });
  return { items: canRead ? query.data ?? [] : [], isLoading: query.isLoading, error: query.error };
}
