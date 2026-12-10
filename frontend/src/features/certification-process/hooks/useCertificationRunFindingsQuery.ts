import { useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import type { EntityId } from '@/shared/entityId';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { queryErrorNotification } from '@/shared/query/queryErrorNotification';
import { nextColumnSort, type ColumnSort } from '@/shared/ui/DataTable/SortableHeader';
import { EMPTY_FINDING_FILTERS, type CertificationFindingFilters, type CertificationFindingGrouping } from '@/features/campaigns/domain/certificationFindings';
import type { CertificationFindingsTableModel } from '@/features/campaigns/domain/certificationFindingsTableModel';
import type { CertificationRunFindingQuery } from '../domain/certificationExecution.types';
import { certificationExecutionsApi } from '../services/certificationExecutionsApi';
import { certificationPersonReadRepository } from '@/features/campaigns/api/certificationPersonReadRepository';

interface Selection {
  runId: EntityId; scopeKey: string; page: number; pageSize: number; search: string; filters: CertificationFindingFilters;
  grouping: CertificationFindingGrouping; sort: ColumnSort | null;
}
const initial = (runId: EntityId, scopeKey: string): Selection => ({ runId, scopeKey, page: 1, pageSize: 50, search: '',
  filters: EMPTY_FINDING_FILTERS, grouping: 'type', sort: { field: 'person', direction: 'asc' } });

export function useCertificationRunFindingsQuery(runId: EntityId, person?: { personId: EntityId; nodeKey?: string }) {
  const scopeKey = `${runId}:${person?.personId ?? ''}:${person?.nodeKey ?? ''}`;
  const [state, setState] = useState(() => initial(runId, scopeKey));
  const selection = state.scopeKey === scopeKey ? state : initial(runId, scopeKey);
  const update = (change: (previous: Selection) => Selection) => setState(previous => change(previous.scopeKey === scopeKey ? previous : initial(runId, scopeKey)));
  const parameters: CertificationRunFindingQuery = {
    page: selection.page, pageSize: selection.pageSize, search: selection.search,
    category: selection.filters.category, criticality: selection.filters.criticality, status: selection.filters.status,
    applicationId: selection.filters.application === 'all' ? undefined : selection.filters.application,
    personId: selection.filters.person === 'all' ? undefined : selection.filters.person,
    grouping: selection.grouping, sortBy: selection.sort?.field ?? '', sortDir: selection.sort?.direction ?? 'asc',
  };
  const query = useQuery({
    ...DOMAIN_QUERIES.certificationCampaignRuns.item,
    queryKey: person ? DOMAIN_QUERIES.certificationCampaignRuns.keys.personFindings(runId, person.personId, person.nodeKey ?? '', parameters)
      : DOMAIN_QUERIES.certificationCampaignRuns.keys.findings(runId, parameters),
    queryFn: ({ signal }) => person ? certificationPersonReadRepository.findings({ runId, ...person }, parameters, signal)
      : certificationExecutionsApi.fetchRunFindings(runId, parameters, signal),
    gcTime: 0,
    meta: queryErrorNotification('No se pudieron cargar los Desvíos de la ejecución.'),
  });
  const table: CertificationFindingsTableModel = {
    ...selection,
    visibleRows: query.data?.items.map(({ deviation, ...presentation }) => ({ ...deviation, ...presentation })) ?? [],
    total: query.data?.total ?? 0, unfilteredTotal: query.data?.unfilteredTotal ?? 0, groups: query.data?.groups ?? [],
    persons: query.data?.persons ?? [],
    page: query.data?.page ?? selection.page,
    hasFilters: Boolean(selection.search.trim()) || Object.values(selection.filters).some(value => value !== 'all'),
    setFilter: (key, value) => update(previous => ({ ...previous, page: 1, filters: { ...previous.filters, [key]: value } })),
    changeSearch: search => update(previous => ({ ...previous, search, page: 1 })),
    changeGrouping: grouping => update(previous => ({ ...previous, grouping, page: 1 })),
    changeSort: field => update(previous => ({ ...previous, sort: nextColumnSort(previous.sort, field), page: 1 })),
    changePage: (page, pageSize) => update(previous => ({ ...previous, page: pageSize === previous.pageSize ? page : 1, pageSize })),
    clearFilters: () => update(previous => ({ ...previous, filters: EMPTY_FINDING_FILTERS, search: '', page: 1 })),
  };
  return { query, table };
}
