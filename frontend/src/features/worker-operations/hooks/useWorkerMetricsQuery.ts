import { useResourcePermission } from '@/features/auth/AuthContext';
import { useQuery } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { workerOperationsApi } from '../api/workerOperationsApi';
import type { QueueMetricsDto } from '../api/workerOperations.dto';

const queries = DOMAIN_QUERIES.executionQueue;

export function useWorkerMetricsQuery(options: { refetchInterval?: number } = {}) {
  const canRead = useResourcePermission('Worker.ReadMetrics');
  return useQuery<QueueMetricsDto>({
    queryKey: queries.keys.metrics,
    queryFn: ({ signal }) => workerOperationsApi.getMetrics(signal),
    ...queries.table,
    enabled: canRead,
    refetchInterval: options.refetchInterval ?? 30_000,
  });
}
