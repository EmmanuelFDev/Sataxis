import { useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import type { EntityId } from '@/shared/entityId';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { queryErrorNotification } from '@/shared/query/queryErrorNotification';
import { certificationExecutionsApi } from '../services/certificationExecutionsApi';

export function useCertificationRunEventsQuery(runId: EntityId, enabled = true) {
  const [selection, setSelection] = useState({ runId, page: 1, pageSize: 100 });
  const page = selection.runId === runId ? selection.page : 1;
  const pageSize = selection.pageSize;
  const query = useQuery({
    ...DOMAIN_QUERIES.certificationCampaignRuns.item,
    queryKey: DOMAIN_QUERIES.certificationCampaignRuns.keys.events(runId, page, pageSize),
    queryFn: ({ signal }) => certificationExecutionsApi.fetchRunEvents(runId, page, pageSize, signal),
    enabled,
    gcTime: 0,
    meta: queryErrorNotification('No se pudo cargar la línea de tiempo de certificación.'),
  });
  return {
    query, page, pageSize,
    changePage: (next: number, size: number) => setSelection({
      runId, page: size === pageSize ? next : 1, pageSize: size,
    }),
  };
}
