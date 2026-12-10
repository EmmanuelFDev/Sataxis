import { useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import type { GridSortModel } from '@mui/x-data-grid';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { queryErrorNotification } from '@/shared/query/queryErrorNotification';
import { certificationPersonReadRepository } from '../api/certificationPersonReadRepository';
import type { CertificationPersonReadScope, CertificationPersonIncidentQuery } from '../domain/certificationPersonRead.types';

export function useCertificationPersonIncidentPage(scope: CertificationPersonReadScope, selectedIncidentId: string) {
  const scopeKey = `${scope.runId}:${scope.personId}:${scope.nodeKey ?? ''}:${selectedIncidentId}`;
  const initial = { scopeKey, page: 1, pageSize: 20, search: '', severity: 'all' as CertificationPersonIncidentQuery['severity'], sort: [] as GridSortModel };
  const [state, setState] = useState(initial);
  const value = state.scopeKey === scopeKey ? state : initial;
  const update = (change: (previous: typeof initial) => typeof initial) => setState(previous => change(previous.scopeKey === scopeKey ? previous : initial));
  const parameters: CertificationPersonIncidentQuery = { page: value.page, pageSize: value.pageSize, search: value.search,
    severity: value.severity, sortBy: value.sort[0]?.field ?? '', sortDir: value.sort[0]?.sort ?? 'asc', selectedIncidentId };
  const query = useQuery({ ...DOMAIN_QUERIES.certificationCampaignRuns.item,
    queryKey: DOMAIN_QUERIES.certificationCampaignRuns.keys.personIncidents(scope.runId, scope.personId, scope.nodeKey ?? '', parameters),
    queryFn: ({ signal }) => certificationPersonReadRepository.incidents(scope, parameters, signal), gcTime: 0,
    meta: queryErrorNotification('No se pudieron cargar las incidencias de la Identidad.'),
  });
  return { query, ...value, rows: query.data?.items ?? [], page: query.data?.page ?? value.page,
    total: query.data?.total ?? 0, unfilteredTotal: query.data?.unfilteredTotal,
    changeSeverity: (severity: CertificationPersonIncidentQuery['severity']) => update(previous => ({ ...previous, severity, page: 1 })),
    changeSearch: (search: string) => update(previous => ({ ...previous, search, page: 1 })),
    changeSort: (sort: GridSortModel) => update(previous => ({ ...previous, sort, page: 1 })),
    changePage: (page: number, pageSize: number) => update(previous => ({ ...previous, page: pageSize === previous.pageSize ? page : 1, pageSize })),
  };
}
