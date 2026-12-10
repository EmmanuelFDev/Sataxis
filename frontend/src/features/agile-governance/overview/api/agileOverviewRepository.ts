import { api } from '@/services/api';
import type { AgileOverviewData } from '../domain/agileOverview.types';
import type { AgileStatus } from '../../shared/domain/agileCommon.types';
import type { AgileStructureKind } from '../../shared/domain/agileStructureKind';
import type { ColumnSort } from '@/shared/ui/DataTable/SortableHeader';

export function getAgileOverview(
  search: string,
  status?: AgileStatus,
  kind?: AgileStructureKind,
  sort?: ColumnSort | null,
  page = 1,
  pageSize = 10,
  signal?: AbortSignal,
): Promise<AgileOverviewData> {
  const params = new URLSearchParams({ search, page: String(page), pageSize: String(pageSize) });
  if (status) params.set('status', status);
  if (kind) params.set('kind', kind);
  if (sort) {
    params.set('sortBy', sort.field);
    params.set('sortDir', sort.direction);
  }
  return api.raw<AgileOverviewData>(
    `/api/agile/overview?${params.toString()}`,
    { signal },
  );
}
