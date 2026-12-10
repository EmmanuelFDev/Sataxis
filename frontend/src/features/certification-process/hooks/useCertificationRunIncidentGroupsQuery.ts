import { useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import type { GridSortModel } from '@mui/x-data-grid';
import type { EntityId } from '@/shared/entityId';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { queryErrorNotification } from '@/shared/query/queryErrorNotification';
import { certificationExecutionsApi } from '../services/certificationExecutionsApi';

export function useCertificationRunIncidentGroupsQuery(runId: EntityId) {
  const initial = () => ({ runId, page: 1, sortBy: '', sortDir: 'asc' as 'asc' | 'desc' });
  const [state, setState] = useState(initial);
  const selection = state.runId === runId ? state : initial();
  const update = (change: Partial<typeof state>) => setState(previous => ({
    ...(previous.runId === runId ? previous : initial()), ...change,
  }));
  const query = useQuery({
    ...DOMAIN_QUERIES.certificationCampaignRuns.item,
    queryKey: DOMAIN_QUERIES.certificationCampaignRuns.keys.incidentGroups(runId, selection.page, 20, selection.sortBy, selection.sortDir),
    queryFn: ({ signal }) => certificationExecutionsApi.fetchRunIncidentGroups(runId, selection.page, 20, selection.sortBy, selection.sortDir, signal),
    gcTime: 0,
    meta: queryErrorNotification('No se pudieron cargar las causas del resumen de certificación.'),
  });
  return { query, selection,
    changePage: (page: number) => update({ page }),
    changeSort: (model: GridSortModel) => update({ page: 1, sortBy: model[0]?.field ?? '', sortDir: model[0]?.sort ?? 'asc' }),
  };
}
