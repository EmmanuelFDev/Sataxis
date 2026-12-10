import { useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import type { GridSortModel } from '@mui/x-data-grid';
import type { EntityId } from '@/shared/entityId';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { queryErrorNotification } from '@/shared/query/queryErrorNotification';
import type { CertificationIncidentAccessQuery, CertificationRunIncidentSummaryDto } from '../domain/certificationExecution.types';
import { certificationExecutionsApi } from '../services/certificationExecutionsApi';

export function useCertificationIncidentDetailQuery(runId: EntityId, row: CertificationRunIncidentSummaryDto) {
  const [activeTab, setActiveTab] = useState<'summary' | 'affected-accesses'>('summary');
  const [selection, setSelection] = useState<CertificationIncidentAccessQuery>({
    page: 1, pageSize: 20, search: '', resultFilter: 'all', sortBy: '', sortDir: 'asc',
  });
  const [deviationPage, setDeviationPage] = useState(1);
  const previewParameters: CertificationIncidentAccessQuery = {
    page: 1, pageSize: 3, search: '', resultFilter: 'all', sortBy: '', sortDir: 'asc',
  };
  const accessQuery = (parameters: CertificationIncidentAccessQuery, enabled: boolean) => ({
    ...DOMAIN_QUERIES.certificationCampaignRuns.item,
    queryKey: DOMAIN_QUERIES.certificationCampaignRuns.keys.incidentAccesses(runId, row.rootItemId, row.id, parameters),
    queryFn: ({ signal }: { signal: AbortSignal }) => certificationExecutionsApi.fetchIncidentAccesses(runId, row.rootItemId, row.id, parameters, signal),
    enabled: enabled && row.incident.affectedAccessCount > 0,
    gcTime: 0,
    meta: queryErrorNotification('No se pudieron cargar los accesos de la incidencia.'),
  });
  const preview = useQuery(accessQuery(previewParameters, activeTab === 'summary'));
  const accesses = useQuery(accessQuery(selection, activeTab === 'affected-accesses'));
  const deviations = useQuery({
    ...DOMAIN_QUERIES.certificationCampaignRuns.item,
    queryKey: DOMAIN_QUERIES.certificationCampaignRuns.keys.incidentDeviations(runId, row.rootItemId, row.id, deviationPage, 20),
    queryFn: ({ signal }) => certificationExecutionsApi.fetchIncidentDeviations(runId, row.rootItemId, row.id, deviationPage, 20, signal),
    enabled: activeTab === 'summary' && row.relatedDeviationCount > 0,
    gcTime: 0,
    meta: queryErrorNotification('No se pudieron cargar los casos relacionados con la incidencia.'),
  });
  return {
    activeTab, setActiveTab, selection, preview, accesses, deviations, deviationPage, setDeviationPage,
    changeSearch: (search: string) => setSelection(previous => ({ ...previous, search, page: 1 })),
    changeFilter: (resultFilter: string) => {
      if (resultFilter === 'all' || resultFilter === 'compliant' || resultFilter === 'deviation' || resultFilter === 'not-evaluable')
        setSelection(previous => ({ ...previous, resultFilter, page: 1 }));
    },
    changePage: (page: number) => setSelection(previous => ({ ...previous, page })),
    changeSort: (model: GridSortModel) => setSelection(previous => ({ ...previous,
      sortBy: model[0]?.field ?? '', sortDir: model[0]?.sort ?? 'asc', page: 1 })),
  };
}
