import { useResourcePermission } from '@/features/auth/AuthContext';
import { useQuery } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { workerOperationsApi } from '../api/workerOperationsApi';
import type { WorkerSettingsDto } from '../api/workerOperations.dto';

const queries = DOMAIN_QUERIES.executionQueue;

export function useWorkerSettingsQuery(options: { refetchInterval?: number } = {}) {
  const canRead = useResourcePermission('Worker.ReadSettings');
  return useQuery<WorkerSettingsDto>({
    queryKey: queries.keys.settings,
    queryFn: ({ signal }) => workerOperationsApi.getSettings(signal),
    ...queries.table,
    enabled: canRead,
    refetchInterval: options.refetchInterval ?? 30_000,
  });
}
