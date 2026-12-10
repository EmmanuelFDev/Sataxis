import { LabelAccordion, LinearPropertyRow } from '@/shared/ui/LabelAccordion/LabelAccordion';
import { Layers, Server, Users } from 'lucide-react';
import type { CertificationScopeSelectionSummary } from '../domain/certificationScopeSelection.types';

export function CampaignRunScopeSelection({
  summary,
  compact = false,
}: {
  summary?: CertificationScopeSelectionSummary | null;
  compact?: boolean;
}) {
  return (
    <LabelAccordion title="Selección del alcance" icon={<Layers />} defaultOpen className="certificationSummaryScope"
      contentClassName={compact
        ? 'grid grid-cols-1 gap-y-3'
        : 'grid grid-cols-1 gap-x-6 gap-y-3 md:grid-cols-2'}>
      <LinearPropertyRow label="Población de Identidades" icon={<Users />} alignTop
        className="!grid-cols-1 !gap-1 !py-0">
        {(summary?.personPopulation.length ? summary.personPopulation : ['Selección no registrada en esta ejecución.'])
          .map((line, index) => <p className="whitespace-pre-line break-words leading-relaxed" key={index}>{line}</p>)}
      </LinearPropertyRow>
      <LinearPropertyRow label="Frontera de Sistemas" icon={<Server />} alignTop
        className="!grid-cols-1 !gap-1 !py-0">
        {(summary?.systemBoundary.length ? summary.systemBoundary : ['Selección no registrada en esta ejecución.'])
          .map((line, index) => <p className="whitespace-pre-line break-words leading-relaxed" key={index}>{line}</p>)}
      </LinearPropertyRow>
      {summary?.usesCurrentNames && (
        <p className={`${compact ? '' : 'md:col-span-2'} pt-1 text-xs text-subtitle-color`}>
          La selección corresponde a esta ejecución. Los nombres se muestran según el catálogo actual.
        </p>
      )}
    </LabelAccordion>
  );
}
