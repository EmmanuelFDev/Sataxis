import { StatusIndicatorPill } from '@/components/PriorityPill';
import { AgileReadOnlyField, AgileReadOnlyGrid } from '@/features/agile-governance/shared/components/AgileReadOnlyDetails';
import { AgileValidityDetails } from '@/features/agile-governance/shared/components/AgileValidityDetails';
import { FormLayout } from '@/shared/ui/FormLayout';
import { Tab, Tabs } from '@/shared/ui/Tabs/Tabs';
import type { SquadDetail } from '../domain/squad.types';

type SquadDetailsTab = 'general' | 'responsibles' | 'validity';

export function SquadDetails({ detail, showStatus = true }: { detail: SquadDetail; showStatus?: boolean }) {
  return (
    <div className="flex min-h-0 w-full flex-1 flex-col">
      <Tabs<SquadDetailsTab> defaultValue="general">
        <Tab name="general" label="Datos generales">
          <FormLayout>
            <FormLayout.Section title="Identificación">
              <AgileReadOnlyGrid cols={2}>
                <AgileReadOnlyField label="Código" value={detail.code} />
                <AgileReadOnlyField label="Nombre" value={detail.name} />
              </AgileReadOnlyGrid>
            </FormLayout.Section>
            <FormLayout.Section title="Pertenencia">
              <AgileReadOnlyGrid cols={showStatus ? 2 : 1}>
                <AgileReadOnlyField label="Tribe" value={detail.tribeName} />
                {showStatus && (
                  <AgileReadOnlyField label="Estado">
                    <StatusIndicatorPill value={detail.status} minimal={false} />
                  </AgileReadOnlyField>
                )}
              </AgileReadOnlyGrid>
            </FormLayout.Section>
            <FormLayout.Section title="Propósito">
              <AgileReadOnlyGrid cols={1}>
                <AgileReadOnlyField label="Objetivo" value={detail.objective} multiline />
              </AgileReadOnlyGrid>
            </FormLayout.Section>
          </FormLayout>
        </Tab>
        <Tab name="responsibles" label="Responsables">
          <FormLayout.Section title="Equipo responsable">
            <AgileReadOnlyGrid cols={2}>
              <AgileReadOnlyField label="Product Owner" value={detail.productOwnerDisplayName} />
              <AgileReadOnlyField label="Líder técnico" value={detail.technicalLeadDisplayName} />
              <AgileReadOnlyField label="Responsable funcional" value={detail.functionalOwnerDisplayName} />
            </AgileReadOnlyGrid>
          </FormLayout.Section>
        </Tab>
        <Tab name="validity" label="Vigencia">
          <AgileValidityDetails validFrom={detail.validFrom} validTo={detail.validTo} />
        </Tab>
      </Tabs>
    </div>
  );
}
