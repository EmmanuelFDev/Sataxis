import { useQuery } from '@tanstack/react-query';
import { Button } from '@/components/ui/button';
import type { EntityId } from '@/shared/entityId';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { certificationExecutionsApi } from '../../../services/certificationExecutionsApi';
import { CertificationRunItemTab } from './CertificationRunItemTab';

export function CertificationRunItemQuery({ runId, itemId }: { runId: EntityId; itemId: string }) {
  const query = useQuery({
    ...DOMAIN_QUERIES.certificationCampaignRuns.item,
    queryKey: DOMAIN_QUERIES.certificationCampaignRuns.keys.evaluation(runId, itemId),
    queryFn: ({ signal }) => certificationExecutionsApi.fetchRunItem(runId, itemId, signal),
  });
  if (query.isPending) return <p role="status" className="text-sm text-secondary-color">Cargando ítem de certificación…</p>;
  if (query.isError) return <div role="alert" className="flex flex-col items-start gap-3">
    <p className="text-sm text-secondary-color">{query.error.message || 'No se pudo consultar el ítem de certificación.'}</p>
    <Button type="button" variant="outline" size="sm" onClick={() => void query.refetch()}>Reintentar</Button>
  </div>;
  return <CertificationRunItemTab item={query.data} />;
}
