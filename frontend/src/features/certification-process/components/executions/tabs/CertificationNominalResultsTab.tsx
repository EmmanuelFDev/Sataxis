import type { EntityId } from '@/shared/entityId';
import { CampaignPersonResultsDataGrid } from '@/features/campaigns/components/CampaignPersonResultsDataGrid';
import type { CertificationPersonAccessDrawerTab } from '@/features/campaigns/components/CertificationPersonAccessDrawer';
import type { CertificationPersonResult } from '@/features/campaigns/domain/campaignTypes';

export interface CertificationNominalResultsTabProps {
  runId: EntityId;
  ianaTimeZone?: string;
  tabPanel?: boolean;
  onPersonOpen?: (person: CertificationPersonResult, initialTab: CertificationPersonAccessDrawerTab) => void;
}

/**
 * Pestaña 2: Resultado nominal consolidado (detalle por persona, filtros de desvíos y trazabilidad de accesos).
 */
export function CertificationNominalResultsTab({
  runId,
  ianaTimeZone,
  tabPanel = false,
  onPersonOpen,
}: CertificationNominalResultsTabProps) {
  return (
    <div className="flex min-h-0 w-full flex-1 flex-col">
      <CampaignPersonResultsDataGrid
        runId={String(runId)}
        ianaTimeZone={ianaTimeZone}
        tabPanel={tabPanel}
        onPersonOpen={onPersonOpen}
      />
    </div>
  );
}
