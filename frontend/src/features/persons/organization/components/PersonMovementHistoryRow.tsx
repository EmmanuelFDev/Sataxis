import type { EntityId } from '@/shared/entityId';
import { PersonAssignmentRow, type PersonAssignmentRowProps } from '../../shared/PersonAssignmentRow';
import { usePersonMovementHistory } from '../hooks/usePersonMovementHistory';

export function PersonMovementHistoryRow({ personId, ...props }: PersonAssignmentRowProps & { personId: EntityId }) {
  const { query, open, changePage } = usePersonMovementHistory(personId, props.id);
  const data = query.data;
  return <PersonAssignmentRow {...props} operationDisplay="history" governedOperations={data?.items ?? []}
    hasActiveOperationWork={data?.hasActiveWork}
    operationHistoryPage={{ representative: data?.representative ?? null, total: data?.total ?? 0,
      page: data?.page ?? 1, pageSize: data?.pageSize ?? 1, loading: query.isFetching,
      error: query.isError, onOpen: open, onRetry: () => { void query.refetch(); }, onPageChange: changePage }} />;
}
