import { useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import type { EntityId } from '@/shared/entityId';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { queryErrorNotification } from '@/shared/query/queryErrorNotification';
import { nextColumnSort, type ColumnSort } from '@/shared/ui/DataTable/SortableHeader';
import { certificationExecutionsApi } from '../services/certificationExecutionsApi';
import type { CertificationRunIncidentQuery } from '../domain/certificationExecution.types';
import { isCertificationIncidentReasonFilter } from '../domain/certificationIncidentReasons';

interface Selection {
  runId: EntityId; page: number; pageSize: number; search: string; reason: string;
  accessFilter: CertificationRunIncidentQuery['accessFilter']; sort: ColumnSort | null;
}
const initial = (runId: EntityId): Selection => ({ runId, page: 1, pageSize: 20, search: '', reason: 'all', accessFilter: 'all', sort: null });

export function useCertificationRunIncidentsQuery(runId: EntityId) {
  const [state, setState] = useState(() => initial(runId));
  const selection = state.runId === runId ? state : initial(runId);
  const update = (change: (previous: Selection) => Selection) => setState(previous => change(previous.runId === runId ? previous : initial(runId)));
  const parameters: CertificationRunIncidentQuery = { page: selection.page, pageSize: selection.pageSize,
    search: selection.search, reason: selection.reason, accessFilter: selection.accessFilter,
    sortBy: selection.sort?.field ?? '', sortDir: selection.sort?.direction ?? 'asc' };
  const query = useQuery({
    ...DOMAIN_QUERIES.certificationCampaignRuns.item,
    queryKey: DOMAIN_QUERIES.certificationCampaignRuns.keys.incidents(runId, parameters),
    queryFn: ({ signal }) => certificationExecutionsApi.fetchRunIncidents(runId, parameters, signal),
    gcTime: 0,
    meta: queryErrorNotification('No se pudieron cargar las incidencias de certificación.'),
  });
  return {
    query, ...selection,
    page: query.data?.page ?? selection.page,
    rows: query.data?.items ?? [], total: query.data?.total ?? 0,
    counts: query.data?.counts ?? { total: 0, withAccesses: 0, withoutAccesses: 0 },
    changeSearch: (search: string) => update(previous => ({ ...previous, search, page: 1 })),
    changeReason: (reason: string) => { if (isCertificationIncidentReasonFilter(reason)) update(previous => ({ ...previous, reason, page: 1 })); },
    changeAccessFilter: (accessFilter: string) => {
      if (accessFilter === 'all' || accessFilter === 'with-accesses' || accessFilter === 'without-accesses')
        update(previous => ({ ...previous, accessFilter, page: 1 }));
    },
    changeSort: (field: string) => update(previous => ({ ...previous, sort: nextColumnSort(previous.sort, field), page: 1 })),
    changePage: (page: number, pageSize: number) => update(previous => ({ ...previous, page: pageSize === previous.pageSize ? page : 1, pageSize })),
    clear: () => update(previous => ({ ...previous, search: '', reason: 'all', accessFilter: 'all', page: 1 })),
  };
}
