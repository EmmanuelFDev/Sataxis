import { useQuery } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import type { EntityId } from '@/shared/entityId';
import { accessChangeTasksApi } from '../api/accessChangeTasksApi';
import type { AccessChangeTaskEvent } from '../domain/accessChangeTask.types';

const queries = DOMAIN_QUERIES.accessChangeTasks;

export function useAccessChangeTaskEventsQuery(
  id: EntityId | null,
  page: number = 1,
  pageSize: number = 30,
  enabled: boolean = true
) {
  const isEnabled = Boolean(id) && enabled;

  const query = useQuery({
    queryKey: [...queries.keys.events(id ?? ''), page, pageSize],
    queryFn: async ({ signal }) => {
      const paged = await accessChangeTasksApi.listEvents(id!, { page, pageSize }, signal);
      const rawItems = paged.items ?? [];
      const events: AccessChangeTaskEvent[] = rawItems.map((item, index) => ({
        id: `${item.executionQueueItemId ?? id}-${item.timestamp}-${index}`,
        timestamp: item.timestamp,
        level: item.level,
        message: item.message,
        detailsJson: item.detailsJson,
        queueName: item.queueName,
        status: item.status,
        lockedByWorkerName: item.lockedByWorkerName,
      }));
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
    ? `No se pudieron cargar los eventos del trabajo. ${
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
