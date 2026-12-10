import { useState } from 'react';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { api } from '@/services/api';
import type { CertificationPersonResultPage } from '@/features/campaigns/domain/campaignTypes';
import type { EntityId } from '@/shared/entityId';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { queryErrorNotification } from '@/shared/query/queryErrorNotification';

export function useCertificationStatusMapQuery(runId: EntityId) {
  const [selection, setSelection] = useState({ runId, page: 1 });
  const page = selection.runId === runId ? selection.page : 1;
  const query = useQuery({
    ...DOMAIN_QUERIES.certificationCampaignRuns.item,
    queryKey: DOMAIN_QUERIES.certificationCampaignRuns.keys.statusMap(runId, page),
    queryFn: ({ signal }) => api.raw<CertificationPersonResultPage>(
      `/api/certificationcampaigns/runs/${encodeURIComponent(runId)}/persons?${new URLSearchParams({
        page: String(page), pageSize: '28', sortBy: 'statusMap', sortDir: 'asc', excludeIncomplete: 'true',
      })}`, { signal }),
    placeholderData: keepPreviousData,
    gcTime: 0,
    meta: queryErrorNotification('No se pudo cargar el mapa de Identidades de certificación.'),
  });
  return { query, changePage: (nextPage: number) => setSelection({ runId, page: nextPage }) };
}
