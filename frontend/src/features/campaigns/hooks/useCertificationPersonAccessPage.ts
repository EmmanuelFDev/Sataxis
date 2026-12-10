import { useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { queryErrorNotification } from '@/shared/query/queryErrorNotification';
import { nextColumnSort, type ColumnSort } from '@/shared/ui/DataTable/SortableHeader';
import type { CertificationPersonAccessFilter, CertificationPersonAccessQuery, CertificationPersonReadScope } from '../domain/certificationPersonRead.types';
import { certificationPersonReadRepository } from '../api/certificationPersonReadRepository';

export function useCertificationPersonAccessPage(scope: CertificationPersonReadScope) {
  const scopeKey = `${scope.runId}:${scope.personId}:${scope.nodeKey ?? ''}`;
  const initial = { scopeKey, page: 1, pageSize: 20, search: '', resultFilter: 'all' as CertificationPersonAccessFilter,
    sort: { field: 'access', direction: 'asc' } as ColumnSort | null };
  const [state, setState] = useState(initial);
  const value = state.scopeKey === scopeKey ? state : initial;
  const update = (change: (previous: typeof initial) => typeof initial) => setState(previous => change(previous.scopeKey === scopeKey ? previous : initial));
  const parameters: CertificationPersonAccessQuery = { page: value.page, pageSize: value.pageSize, search: value.search,
    resultFilter: value.resultFilter, sortBy: value.sort?.field ?? '', sortDir: value.sort?.direction ?? 'asc' };
  const query = useQuery({ ...DOMAIN_QUERIES.certificationCampaignRuns.item,
    queryKey: DOMAIN_QUERIES.certificationCampaignRuns.keys.personAccesses(scope.runId, scope.personId, scope.nodeKey ?? '', parameters),
    queryFn: ({ signal }) => certificationPersonReadRepository.accesses(scope, parameters, signal), gcTime: 0,
    meta: queryErrorNotification('No se pudieron cargar los accesos de la Identidad.'),
  });
  return { query, ...value, rows: query.data?.items.map(({ key, evaluation }) => ({ ...evaluation, key })) ?? [],
    page: query.data?.page ?? value.page, total: query.data?.total ?? 0, unfilteredTotal: query.data?.unfilteredTotal,
    changeFilter: (resultFilter: CertificationPersonAccessFilter) => update(previous => ({ ...previous, resultFilter, page: 1 })),
    changeSearch: (search: string) => update(previous => ({ ...previous, search, page: 1 })),
    changeSort: (field: string) => update(previous => ({ ...previous, sort: nextColumnSort(previous.sort, field), page: 1 })),
    changePage: (page: number, pageSize: number) => update(previous => ({ ...previous, page: pageSize === previous.pageSize ? page : 1, pageSize })),
  };
}
