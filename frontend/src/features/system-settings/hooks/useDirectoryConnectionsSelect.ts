import { useQuery } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import type { EntityId } from '@/shared/entityId';
import { api } from '@/services/api';

export interface DirectoryConnectionOption {
  id: EntityId;
  code: string;
  name: string;
  server: string;
  port: number;
  useSsl: boolean;
  authenticationType: string;
  domain: string;
  credentialConfigured: boolean;
}

export function useDirectoryConnectionsSelect(enabled = true) {
  return useQuery({
    queryKey: [...DOMAIN_QUERIES.technicalConnections.keys.select, 'external-directory'],
    queryFn: ({ signal }) => api.raw<DirectoryConnectionOption[]>('/api/configuration/externaldirectory/connections', { signal: signal }),
    ...DOMAIN_QUERIES.technicalConnections.select,
    enabled,
  });
}
