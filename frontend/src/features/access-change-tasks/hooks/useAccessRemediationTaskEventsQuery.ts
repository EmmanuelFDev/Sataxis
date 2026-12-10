import { useQuery } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import type { EntityId } from '@/shared/entityId';
import { accessRemediationTasksApi } from '../api/accessRemediationTasksApi';
import { mapAccessRemediationEvent } from '../domain/accessRemediationTask.mapper';
import type { AccessRemediationEvent } from '../domain/accessRemediationTask.types';

const queries = DOMAIN_QUERIES.accessRemediationTasks;

export function useAccessRemediationTaskEventsQuery(
  id: EntityId | null,
  page: number = 1,
  pageSize: number = 50,
  enabled: boolean = true
) {
  const isEnabled = Boolean(id) && enabled;

  const query = useQuery({
    queryKey: [...queries.keys.events(id ?? ''), page, pageSize],
    queryFn: async ({ signal }) => {
      const paged = await accessRemediationTasksApi.listEvents(id!, { page, pageSize }, signal);
      const rawItems = paged.items ?? [];
      const events: AccessRemediationEvent[] = rawItems.map(mapAccessRemediationEvent);
      return {
        events,
        total: paged.total ?? events.length,
        page: paged.page ?? page,
        pageSize: paged.pageSize ?? pageSize,
      };
    },
    enabled: isEnabled,
    ...queries.table,
  });

  const errorMessage = query.isError
    ? `No se pudieron cargar los eventos de la operación de acceso. ${
        query.error instanceof Error ? query.error.message : ''
      }`
    : '';

  return {
    ...query,
    events: query.data?.events ?? [],
    total: query.data?.total ?? 0,
    page: query.data?.page ?? page,
    pageSize: query.data?.pageSize ?? pageSize,
    errorMessage,
  };
}
