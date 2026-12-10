import { useQuery } from '@tanstack/react-query';
import { useLocation } from 'react-router-dom';
import { api } from '@/services/api';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useEntityNavigation } from '@/shared/hooks/useEntityNavigation';
import { ConnectorRunOutputDrawer } from './ConnectorDialogs';

interface CaptureDetail {
  id: string; runNumber: string; status: string; startedAt: string; finishedAt: string | null;
  recordsRead: number; recordsNormalized: number; errorCount: number; warningCount: number; summary: string;
}

function captureSelection(value: unknown) {
  if (!value || typeof value !== 'object' || !('connectorRunId' in value) || typeof value.connectorRunId !== 'string'
    || !('mode' in value) || value.mode !== 'view') return null;
  return value.connectorRunId;
}

export function ConnectorRunNavigationDetail() {
  const location = useLocation();
  const id = captureSelection(location.state);
  return id ? <CaptureById key={`${location.key}:${id}`} id={id} /> : null;
}

function CaptureById({ id }: { id: string }) {
  const navigateEntity = useEntityNavigation();
  const query = useQuery({
    ...DOMAIN_QUERIES.connectorRuns.item,
    queryKey: DOMAIN_QUERIES.connectorRuns.keys.item(id),
    queryFn: ({ signal }) => api.raw<CaptureDetail>(`/api/connectorruns/${encodeURIComponent(id)}`, { signal: signal }),
  });
  return <ConnectorRunOutputDrawer runId={id} status={query.data?.status} warningCount={query.data?.warningCount}
    title={query.data ? `Captura · ${query.data.runNumber}` : 'Captura del Conector'}
    data={query.isError ? { summary: 'La captura no está disponible o ya no tenés permiso para consultarla.' }
      : query.data ?? { summary: 'Cargando captura…' }} onClose={() => navigateEntity({
        strategy: 'state', selection: [['connectorRunId', null]],
      }, { replace: true })} />;
}
