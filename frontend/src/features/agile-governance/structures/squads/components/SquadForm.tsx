import { useResourcePermission } from '@/features/auth/AuthContext';
import { useCatalogPermissions } from '@/features/auth/useCatalogPermissions';
import type { Dispatch, SetStateAction } from 'react';
import { Tab, Tabs } from '@/shared/ui/Tabs/Tabs';
import type { SquadFormValues } from '../domain/squad.types';
import { AgileStructureRoleConfigurationsTab } from '../../../role-configurations/components/AgileStructureRoleConfigurationsTab';
import type { AgileRoleConfigurationStructureReference } from '../../../role-configurations/domain/agileRoleConfiguration.types';
import { SquadGeneralTab } from './tabs/SquadGeneralTab';
import { SquadResponsiblesTab } from './tabs/SquadResponsiblesTab';
import { SquadValidityTab } from './tabs/SquadValidityTab';
import { SquadAssignedPeopleTab } from './tabs/SquadAssignedPeopleTab';
import type { GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';
import { OperationalAlerts } from '@/shared/ui/OperationalAlerts';
import { FullscreenFormHeader } from '@/shared/ui/FullscreenFormHeader';
import { Network } from 'lucide-react';

type SquadFormTab = 'general' | 'responsibles' | 'configurations' | 'assigned-people' | 'validity';

const ERROR_FIELDS_BY_TAB = {
  general: ['code', 'name', 'status', 'tribe', 'objective'],
  responsibles: ['productOwner', 'technicalLead', 'functionalOwner'],
  configurations: [],
  'assigned-people': [],
  validity: ['validity'],
} satisfies Record<SquadFormTab, readonly string[]>;

export function SquadForm({
  values,
  setValues,
  isEditing,
  configurationContext,
  canManageConfigurations = false,
  isCreate = false,
  governedOperations = [],
  pendingOperations,
  errors,
}: {
  values: SquadFormValues;
  setValues: Dispatch<SetStateAction<SquadFormValues>>;
  isEditing: boolean;
  configurationContext?: AgileRoleConfigurationStructureReference;
  canManageConfigurations?: boolean;
  isCreate?: boolean;
  governedOperations?: GovernedOperationSummary[];
  pendingOperations?: GovernedOperationSummary[];
  errors: Record<string, string>;
}) {
  const permissions = useCatalogPermissions('AgileSquad');
  const canEditAttributes = isEditing && (isCreate ? permissions.create : permissions.update);
  const canReadAgileRoles = useResourcePermission('AgileRole.Read');
  return (
    <div className="flex flex-1 min-h-0 flex-col w-full h-full">
      <FullscreenFormHeader title={values.name || 'Squad'} description="Equipo Agile, responsables y vigencia." icon={<Network size={20} />} />
      <Tabs<SquadFormTab>
        defaultValue="general"
        validationErrors={errors}
        errorFieldsByTab={ERROR_FIELDS_BY_TAB}
        className="h-full flex-1"
        contentClassName="h-full flex-1 min-h-0 flex flex-col"
      >
        <Tab name="general" label="Datos generales">
          <div className="flex flex-col gap-4">
            <SquadGeneralTab
              values={values}
              setValues={setValues}
              isEditing={canEditAttributes}
              errors={errors}
            />
            <OperationalAlerts governedOperations={governedOperations} pendingOperations={pendingOperations} />
          </div>
        </Tab>
        <Tab name="responsibles" label="Responsables">
          <SquadResponsiblesTab
            values={values}
            setValues={setValues}
            isEditing={canEditAttributes}
            errors={errors}
          />
        </Tab>
        {configurationContext && canReadAgileRoles && (
          <Tab name="configurations" label="Roles Agile">
            <AgileStructureRoleConfigurationsTab
              structure={configurationContext}
              canManage={canManageConfigurations}
            />
          </Tab>
        )}
        {configurationContext && (
          <Tab name="assigned-people" label="Asignaciones">
            <SquadAssignedPeopleTab
              structure={configurationContext}
              canManage={isEditing}
            />
          </Tab>
        )}
        <Tab name="validity" label="Vigencia">
          <SquadValidityTab
            values={values}
            setValues={setValues}
            isEditing={isEditing && permissions.updateValidity}
            error={errors.validity}
          />
        </Tab>
      </Tabs>
    </div>
  );
}
