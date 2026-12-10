import { useQuery } from '@tanstack/react-query';
import { api } from '@/services/api';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import type { EntityId } from '@/shared/entityId';
import type { ColumnSort } from '@/shared/ui/DataTable/SortableHeader';
import type { ExecutionQueueTracePage, ExecutionQueueTraceSection } from '../executionQueueTraceTypes';

export interface TraceFilters { search: string; status: string; directChildrenOnly?: boolean }

export async function fetchExecutionQueueTrace(id: EntityId, section: ExecutionQueueTraceSection, page: number,
  pageSize: number, sort: ColumnSort | null, filters: TraceFilters, signal?: AbortSignal) {
  const params = new URLSearchParams({ section, page: String(page), pageSize: String(pageSize),
    search: filters.search.trim(), status: filters.status });
  if (section === 'jobs' && filters.directChildrenOnly) params.set('directChildrenOnly', 'true');
  if (sort) { params.set('sortBy', sort.field); params.set('sortDir', sort.direction); }
  return api.raw<ExecutionQueueTracePage>(`/api/executionqueue/${encodeURIComponent(id)}/trace?${params}`, { signal: signal });
}

export function useExecutionQueueTrace(id: EntityId, section: ExecutionQueueTraceSection, page: number, pageSize: number,
  sort: ColumnSort | null = null, filters: TraceFilters = { search: '', status: '' }) {
  const queries = DOMAIN_QUERIES.executionQueue;
  return useQuery({
    queryKey: [...queries.keys.trace(id), { section, page, pageSize, sort, ...filters }],
    queryFn: ({ signal }) => fetchExecutionQueueTrace(id, section, page, pageSize, sort, filters, signal),
    ...queries.item,
    placeholderData: (previous) => previous?.queueItemId === id ? previous : undefined,
    refetchInterval: 30_000,
  });
}
