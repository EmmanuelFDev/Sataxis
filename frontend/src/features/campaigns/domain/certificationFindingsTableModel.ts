import type { ColumnSort } from '@/shared/ui/DataTable/SortableHeader';
import type { CertificationFindingFilters, CertificationFindingGrouping, CertificationFindingRow } from './certificationFindings';

export interface CertificationFindingsTableModel {
  visibleRows: CertificationFindingRow[];
  total: number; unfilteredTotal: number; groups: readonly { key: string; label: string; count: number }[];
  persons: readonly { id: string; name: string; employeeNumber: string }[];
  filters: CertificationFindingFilters; search: string; grouping: CertificationFindingGrouping; sort: ColumnSort | null;
  page: number; pageSize: number; hasFilters: boolean;
  setFilter: <Key extends keyof CertificationFindingFilters>(key: Key, value: CertificationFindingFilters[Key]) => void;
  changeSearch: (value: string) => void; changeGrouping: (value: CertificationFindingGrouping) => void;
  changeSort: (field: string) => void; changePage: (page: number, pageSize: number) => void; clearFilters: () => void;
}
