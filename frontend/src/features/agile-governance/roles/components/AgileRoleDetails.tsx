import { TechnicalPermissionListSelector } from '@/features/catalog/TechnicalPermissionListSelector';
import { TechnicalRoleListSelector } from '@/features/catalog/TechnicalRoleListSelector';
import { StatusIndicatorPill } from '@/components/PriorityPill';
import {
  AgileReadOnlyField,
  AgileReadOnlyGrid,
} from '@/features/agile-governance/shared/components/AgileReadOnlyDetails';
import { AgileValidityDetails } from '@/features/agile-governance/shared/components/AgileValidityDetails';
import { FormLayout } from '@/shared/ui/FormLayout';
import { Tab, Tabs } from '@/shared/ui/Tabs/Tabs';
import type { AgileRoleDetail } from '../domain/agileRole.types';

type AgileRoleDetailsTab =
  | 'general'
  | 'technical-roles'
  | 'technical-permissions'
  | 'validity';

export function AgileRoleDetails({ detail }: { detail: AgileRoleDetail }) {
  return (
    <div className="flex min-h-0 w-full flex-1 flex-col">
      <Tabs<AgileRoleDetailsTab> defaultValue="general">
        <Tab name="general" label="Datos generales">
          <FormLayout>
            <FormLayout.Section title="Identificación">
              <AgileReadOnlyGrid cols={2}>
                <AgileReadOnlyField label="Código" value={detail.code} />
                <AgileReadOnlyField label="Nombre" value={detail.name} />
              </AgileReadOnlyGrid>
            </FormLayout.Section>
            <FormLayout.Section title="Definición">
              <AgileReadOnlyGrid cols={2}>
                <AgileReadOnlyField label="Estado">
                  <StatusIndicatorPill value={detail.status} minimal={false} />
                </AgileReadOnlyField>
                <AgileReadOnlyField label="Configuraciones" value={detail.assignmentCount} />
                <AgileReadOnlyField
                  label="Descripción"
                  value={detail.description}
                  multiline
                  className="sm:col-span-2"
                />
              </AgileReadOnlyGrid>
            </FormLayout.Section>
          </FormLayout>
        </Tab>
        <Tab name="technical-roles" label="Roles técnicos">
          <TechnicalRoleListSelector
            displayMode="selected-only"
            selectedItems={detail.technicalRoles}
            maxHeight={350}
            minHeight="compact"
          />
        </Tab>
        <Tab name="technical-permissions" label="Permisos técnicos">
          <TechnicalPermissionListSelector
            displayMode="selected-only"
            selectedItems={detail.technicalPermissions}
            maxHeight={350}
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
