import { useMemo, useState } from 'react';
import { nextColumnSort, type ColumnSort } from '@/shared/ui/DataTable/SortableHeader';
import type { CertificationAccessDeviationDto, CertificationEvaluationDto } from '@/features/certification-process/domain/certificationExecution.types';
import { buildCertificationFindings, EMPTY_FINDING_FILTERS, filterCertificationFindings, FINDING_CATEGORY_ORDER,
  type CertificationFindingFilters, type CertificationFindingGrouping, type CertificationFindingRow } from '../domain/certificationFindings';

function sortValue(row: CertificationFindingRow, field: string): string | number {
  switch (field) {
    case 'person': return `${row.personDisplayName} ${row.accountName} ${row.employeeNumber}`;
    case 'application': return row.applicationLabel;
    case 'result': return row.resultTitle;
    case 'recommendation': return row.recommendationLabel;
    case 'criticality': return row.criticalityLabel;
    case 'status': return row.statusLabel;
    case 'createdAt': case 'updatedAt': case 'dueDate': return Date.parse(row[field] || '') || 0;
    default: return row.deviationNumber;
  }
}

export function useCertificationFindingsTable(
  deviations: readonly CertificationAccessDeviationDto[],
  evaluations: readonly CertificationEvaluationDto[],
) {
  const [filters, setFilters] = useState<CertificationFindingFilters>(EMPTY_FINDING_FILTERS);
  const [search, setSearch] = useState('');
  const [grouping, setGrouping] = useState<CertificationFindingGrouping>('type');
  const [sort, setSort] = useState<ColumnSort | null>({ field: 'person', direction: 'asc' });
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(50);
  const rows = useMemo(() => buildCertificationFindings(deviations, evaluations), [deviations, evaluations]);
  const filtered = useMemo(() => filterCertificationFindings(rows, filters, search), [rows, filters, search]);
  const ordered = useMemo(() => [...filtered].sort((left, right) => {
    const groupOrder = grouping === 'type'
      ? FINDING_CATEGORY_ORDER.indexOf(left.category) - FINDING_CATEGORY_ORDER.indexOf(right.category)
      : grouping === 'criticality' ? left.criticalityLabel.localeCompare(right.criticalityLabel, 'es')
        : grouping === 'person' ? left.personDisplayName.localeCompare(right.personDisplayName, 'es') : 0;
    if (groupOrder !== 0) return groupOrder;
    if (!sort) return 0;
    const a = sortValue(left, sort.field), b = sortValue(right, sort.field);
    const comparison = typeof a === 'number' && typeof b === 'number' ? a - b
      : String(a).localeCompare(String(b), 'es', { sensitivity: 'base', numeric: true });
    return comparison * (sort.direction === 'asc' ? 1 : -1)
      || String(left.id).localeCompare(String(right.id));
  }), [filtered, grouping, sort]);
  const currentPage = Math.min(page, Math.max(1, Math.ceil(filtered.length / pageSize)));
  const setFilter = <Key extends keyof CertificationFindingFilters>(key: Key, value: CertificationFindingFilters[Key]) => {
    setFilters(previous => ({ ...previous, [key]: value })); setPage(1);
  };
  return {
    rows, filtered, filters, search, grouping, sort, page: currentPage, pageSize,
    visibleRows: ordered.slice((currentPage - 1) * pageSize, currentPage * pageSize),
    hasFilters: Boolean(search.trim()) || Object.values(filters).some(value => value !== 'all'),
    setFilter,
    changeSearch: (value: string) => { setSearch(value); setPage(1); },
    changeGrouping: (value: CertificationFindingGrouping) => { setGrouping(value); setPage(1); },
    changeSort: (field: string) => { setSort(value => nextColumnSort(value, field)); setPage(1); },
    changePage: (value: number, size: number) => { setPage(value); setPageSize(size); },
    clearFilters: () => { setFilters(EMPTY_FINDING_FILTERS); setSearch(''); setPage(1); },
  };
}
