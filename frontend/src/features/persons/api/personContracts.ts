import type { ColumnSort } from '@/shared/ui/DataTable/SortableHeader';
import type { PersonEmploymentStatus } from '../form/domain/personPresentation';

export type PersonStatusFilter = 'all' | 'All' | PersonEmploymentStatus;

export interface PersonListQueryParams {
  page: number;
  pageSize: number;
  search?: string;
  status?: PersonStatusFilter;
  costCenterId?: string;
  sort?: ColumnSort | null;
}
