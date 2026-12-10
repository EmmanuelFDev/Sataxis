import { Input } from '@/components/ui/input';
import { useResourcePermission } from '@/features/auth/AuthContext';
import { AgileValidityDetails } from '@/features/agile-governance/shared/components/AgileValidityDetails';
import { FormLayout } from '@/shared/ui/FormLayout';
import { Tab, Tabs } from '@/shared/ui/Tabs/Tabs';
import type { AgileRoleConfigurationDetail } from '../domain/agileRoleConfiguration.types';
import { AgileRoleConfigurationAssignedIdentitiesTab } from './tabs/AgileRoleConfigurationAssignedIdentitiesTab';
import { AgileRoleConfigurationTechnicalAssignmentsTab } from './tabs/AgileRoleConfigurationTechnicalAssignmentsTab';

type AgileRoleConfigurationDetailsTab =
  | 'general'
  | 'technical-roles'
  | 'technical-permissions'
  | 'assigned-identities'
  | 'validity';

export function AgileRoleConfigurationDetails({
  detail,
}: {
  detail: AgileRoleConfigurationDetail;
}) {
  const canReadRoles = useResourcePermission('TechnicalRole.Read');
  const canReadPermissions = useResourcePermission('TechnicalPermission.Read');
  const canReadPersons = useResourcePermission('Person.Read');
  return (
    <div className="flex min-h-0 w-full flex-1 flex-col h-full">
      <Tabs<AgileRoleConfigurationDetailsTab>
        defaultValue="general"
        className="h-full flex-1"
        contentClassName="h-full flex-1 min-h-0 flex flex-col"
      >
        <Tab name="general" label="Datos generales">
          <FormLayout>
            <FormLayout.Section
            >
              <FormLayout.Grid cols={2}>
                <FormLayout.Item label="Tipo de estructura" htmlFor="agile-configuration-structure-type">
                  <Input id="agile-configuration-structure-type" value={detail.structureType} disabled />
                </FormLayout.Item>
                <FormLayout.Item label="Estructura" htmlFor="agile-configuration-structure">
                  <Input id="agile-configuration-structure" value={detail.structureName} disabled />
                </FormLayout.Item>
                <FormLayout.Item label="Rol Agile" htmlFor="agile-configuration-role">
                  <Input id="agile-configuration-role" value={detail.agileRoleName} disabled />
                </FormLayout.Item>
                <FormLayout.Item label="Código del Rol Agile" htmlFor="agile-configuration-role-code">
                  <Input id="agile-configuration-role-code" value={detail.agileRoleCode} disabled />
                </FormLayout.Item>
                <FormLayout.Item label="Estado" htmlFor="agile-configuration-status">
                  <Input id="agile-configuration-status" value={detail.status} disabled />
                </FormLayout.Item>
                <FormLayout.Item label="Identidades vigentes" htmlFor="agile-configuration-assigned-people">
                  <Input id="agile-configuration-assigned-people" value={String(detail.assignedPeople)} disabled />
                </FormLayout.Item>
              </FormLayout.Grid>
            </FormLayout.Section>
          </FormLayout>
        </Tab>
        <Tab name="technical-roles" label="Roles técnicos" hidden={!canReadRoles}>
          <AgileRoleConfigurationTechnicalAssignmentsTab
            kind="role"
            items={detail.technicalRoles}
          />
        </Tab>
        <Tab name="technical-permissions" label="Permisos técnicos" hidden={!canReadPermissions}>
          <AgileRoleConfigurationTechnicalAssignmentsTab
            kind="permission"
            items={detail.technicalPermissions}
          />
        </Tab>
        <Tab name="assigned-identities" label="Asignaciones" hidden={!canReadPersons}>
          <AgileRoleConfigurationAssignedIdentitiesTab
            agileRoleId={detail.agileRoleId}
            structureType={detail.structureType}
            structureId={detail.structureId}
          />
        </Tab>
        <Tab name="validity" label="Vigencia">
          <AgileValidityDetails validFrom={detail.validFrom} validTo={detail.validTo} />
        </Tab>
      </Tabs>
    </div>
  );
}
