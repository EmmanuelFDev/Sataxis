import { useQuery } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { api } from '@/services/api';
import type { TestDataSetDefinition } from '../domain/testDataSet.types';

export function useTestDataSetsQuery(enabled: boolean) {
  return useQuery<TestDataSetDefinition[], Error>({
    queryKey: DOMAIN_QUERIES.testDataSets.keys.select,
    queryFn: ({ signal }) => api.raw<TestDataSetDefinition[]>('/api/configuration/demo/sets', { signal }),
    enabled,
    ...DOMAIN_QUERIES.testDataSets.select,
  });
}
