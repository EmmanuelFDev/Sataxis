import { BusinessProcessDualListSelector } from '@/features/business-processes/components/BusinessProcessDualListSelector';
import { StatusIndicatorPill } from '@/components/PriorityPill';
import { AgileReadOnlyField, AgileReadOnlyGrid } from '@/features/agile-governance/shared/components/AgileReadOnlyDetails';
import { AgileValidityDetails } from '@/features/agile-governance/shared/components/AgileValidityDetails';
import { FormLayout } from '@/shared/ui/FormLayout';
import { Tab, Tabs } from '@/shared/ui/Tabs/Tabs';
import type { TribeDetail } from '../domain/tribe.types';

type TribeDetailsTab = 'general' | 'responsibles' | 'processes' | 'validity';

export function TribeDetails({ detail, showStatus = true }: { detail: TribeDetail; showStatus?: boolean }) {
  return (
    <div className="flex min-h-0 w-full flex-1 flex-col">
      <Tabs<TribeDetailsTab> defaultValue="general">
        <Tab name="general" label="Datos generales">
          <FormLayout>
            <FormLayout.Section title="Identificación">
              <AgileReadOnlyGrid cols={2}>
                <AgileReadOnlyField label="Código" value={detail.code} />
                <AgileReadOnlyField label="Nombre" value={detail.name} />
              </AgileReadOnlyGrid>
            </FormLayout.Section>
            <FormLayout.Section title="Definición">
              <AgileReadOnlyGrid cols={showStatus ? 2 : 1}>
                {showStatus && (
                  <AgileReadOnlyField label="Estado">
                    <StatusIndicatorPill value={detail.status} minimal={false} />
                  </AgileReadOnlyField>
                )}
                <AgileReadOnlyField label="Unidad patrocinadora" value={detail.sponsorOrganizationUnitName} />
              </AgileReadOnlyGrid>
              <AgileReadOnlyGrid cols={1}>
                <AgileReadOnlyField label="Descripción" value={detail.description} multiline />
              </AgileReadOnlyGrid>
            </FormLayout.Section>
          </FormLayout>
        </Tab>
        <Tab name="responsibles" label="Responsables">
          <FormLayout.Section title="Gobierno">
            <AgileReadOnlyGrid cols={1}>
              <AgileReadOnlyField label="Responsable de la Tribe" value={detail.ownerPersonDisplayName} />
            </AgileReadOnlyGrid>
          </FormLayout.Section>
        </Tab>
        <Tab name="processes" label="Procesos">
          <BusinessProcessDualListSelector
            selectedIds={detail.businessProcessIds}
            displayMode="selected-only"
            label=""
            maxHeight="350px"
            minHeight="compact"
          />
        </Tab>
        <Tab name="validity" label="Vigencia">
          <AgileValidityDetails validFrom={detail.validFrom} validTo={detail.validTo} />
        </Tab>
      </Tabs>
    </div>
  );
}
