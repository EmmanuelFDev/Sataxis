import { useMemo, useState } from 'react';
import { nextColumnSort, type ColumnSort } from '@/shared/ui/DataTable/SortableHeader';
import type { CertificationRunIncidentDto } from '../domain/certificationExecution.types';
import { normalizeSearchText } from '@/shared/utils/textSearch';
import {
  isCertificationIncidentReasonFilter,
  type CertificationIncidentReasonFilter,
} from '../domain/certificationIncidentReasons';

export type CertificationIncidentAccessFilter = 'all' | 'with-accesses' | 'without-accesses';

export function useCertificationIncidentsTable(incidents: readonly CertificationRunIncidentDto[]) {
  const [search, setSearch] = useState('');
  const [reason, setReason] = useState<CertificationIncidentReasonFilter>('all');
  const [accessFilter, setAccessFilter] = useState<CertificationIncidentAccessFilter>('all');
  const [sort, setSort] = useState<ColumnSort | null>(null);
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(20);
  const filtered = useMemo(() => incidents.filter(row => {
    const text = normalizeSearchText([row.personName, row.employeeNumber, row.incident.accountName, row.incident.connectorName,
      row.incident.title, ...row.incident.applications].join(' '));
    const matchesAccess = accessFilter === 'all'
      || (accessFilter === 'with-accesses' && row.incident.affectedAccessCount > 0)
      || (accessFilter === 'without-accesses' && row.incident.affectedAccessCount === 0);
    return matchesAccess
      && (reason === 'all' || row.incident.reasonCode === reason)
      && text.includes(normalizeSearchText(search));
  }), [accessFilter, incidents, reason, search]);
  const ordered = useMemo(() => [...filtered].sort((a, b) => {
    if (!sort) return 0;
    const value = (row: CertificationRunIncidentDto): string | number => {
      switch (sort.field) {
        case 'person': return row.personName;
        case 'connector': return row.incident.connectorName;
        case 'affected': return row.incident.affectedAccessCount;
        default: return row.incident.title;
      }
    };
    const left = value(a), right = value(b);
    return (typeof left === 'number' && typeof right === 'number' ? left - right
      : String(left).localeCompare(String(right), 'es', { numeric: true, sensitivity: 'base' }))
      * (sort.direction === 'asc' ? 1 : -1) || a.id.localeCompare(b.id);
  }), [filtered, sort]);
  const currentPage = Math.min(page, Math.max(1, Math.ceil(ordered.length / pageSize)));
  return {
    search, reason, accessFilter, sort, page: currentPage, pageSize, total: ordered.length,
    rows: ordered.slice((currentPage - 1) * pageSize, currentPage * pageSize),
    changeSearch: (value: string) => { setSearch(value); setPage(1); },
    changeReason: (value: string) => {
      if (isCertificationIncidentReasonFilter(value)) {
        setReason(value);
        setPage(1);
      }
    },
    changeAccessFilter: (value: string) => {
      if (value === 'all' || value === 'with-accesses' || value === 'without-accesses') {
        setAccessFilter(value);
        setPage(1);
      }
    },
    changeSort: (field: string) => { setSort(previous => nextColumnSort(previous, field)); setPage(1); },
    changePage: (value: number, size: number) => { setPage(value); setPageSize(size); },
    clear: () => { setSearch(''); setReason('all'); setAccessFilter('all'); setPage(1); },
  };
}
