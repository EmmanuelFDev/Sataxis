import type { EntityId } from '@/shared/entityId';
import { CertificationHierarchyPanel } from '@/features/campaigns/components/CertificationHierarchyPanel';
import type { CertificationHierarchyEngine } from '@/features/campaigns/hooks/useCertificationHierarchyEngine';
import type { CertificationHierarchyLoadingPolicy } from '@/features/campaigns/domain/certificationHierarchyLoadingPolicy';
import type { AnyRecord } from '@/utils/display';

export interface CertificationHierarchyTabProps {
  runId: EntityId;
  ianaTimeZone: string;
  evaluations?: AnyRecord[];
  personResults?: unknown[];
  technicalScopeApplications?: unknown[];
  evidenceSources?: unknown[];
  initialLoadDepth?: number;
  initialExpandedDepth?: number;
  engine?: CertificationHierarchyEngine;
  loadingPolicy: CertificationHierarchyLoadingPolicy;
}

/**
 * Pestaña Jerarquía: exploración de nodos organizacionales y frontera técnica, cuentas huérfanas y accesos.
 */
export function CertificationHierarchyTab({
  runId,
  ianaTimeZone,
  evaluations = [],
  personResults = [],
  technicalScopeApplications = [],
  evidenceSources = [],
  initialLoadDepth = 0,
  initialExpandedDepth = 0,
  engine,
  loadingPolicy,
}: CertificationHierarchyTabProps) {
  return (
    <div className="flex h-full min-h-0 w-full flex-1 flex-col overflow-hidden">
      <CertificationHierarchyPanel
        runId={String(runId)}
        ianaTimeZone={ianaTimeZone}
        evaluations={evaluations}
        personResults={personResults}
        technicalScopeApplications={technicalScopeApplications}
        evidenceSources={evidenceSources}
        initialLoadDepth={initialLoadDepth}
        initialExpandedDepth={initialExpandedDepth}
        engine={engine}
        loadingPolicy={loadingPolicy}
      />
    </div>
  );
}
