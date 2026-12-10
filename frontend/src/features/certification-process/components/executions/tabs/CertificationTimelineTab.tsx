import type { EntityId } from '@/shared/entityId';
import { CampaignRunTimeline } from '@/features/campaigns/components/CampaignRunTimeline';
import { Button } from '@/components/ui/button';
import { Pagination } from '@/shared/ui/Pagination/Pagination';
import { RefreshButton } from '@/shared/ui/Buttons/RefreshButton';
import { useCertificationRunEventsQuery } from '../../../hooks/useCertificationRunEventsQuery';

export interface CertificationTimelineTabProps {
  runId: EntityId;
  ianaTimeZone: string;
  enabled?: boolean;
}

/**
 * Pestaña 3: Línea de tiempo y trazabilidad cronológica de eventos de la ejecución.
 */
export function CertificationTimelineTab({
  runId,
  ianaTimeZone,
  enabled = true,
}: CertificationTimelineTabProps) {
  const { query, changePage } = useCertificationRunEventsQuery(runId, enabled);
  if (query.isError && !query.data) return <div role="alert" className="flex flex-col items-start gap-3">
    <p className="text-sm text-secondary-color">{query.error.message || 'No se pudo cargar la línea de tiempo.'}</p>
    <Button type="button" variant="outline" size="sm" onClick={() => void query.refetch()}>Reintentar</Button>
  </div>;
  if (!query.data) return <p role="status" className="text-sm text-secondary-color">Cargando línea de tiempo…</p>;
  return (
    <div className="flex min-h-0 w-full flex-1 flex-col">
      <CampaignRunTimeline
        events={query.data.items}
        runId={String(runId)}
        ianaTimeZone={ianaTimeZone}
        eventOffset={(query.data.page - 1) * query.data.pageSize}
      />
      <Pagination page={query.data.page} pageSize={query.data.pageSize} total={query.data.total}
        loading={query.isFetching} itemLabel={query.data.total === 1 ? 'evento' : 'eventos'} pageSizeOptions={[25, 50, 100]}
        onPageChange={changePage} additionalControls={<RefreshButton onRefresh={() => void query.refetch()} />} />
    </div>
  );
}
