import { useResourcePermission } from '@/features/auth/AuthContext';
import { useCatalogPermissions } from '@/features/auth/useCatalogPermissions';
import type { Dispatch, SetStateAction } from 'react';
import { Tab, Tabs } from '@/shared/ui/Tabs/Tabs';
import type { TribeFormValues } from '../domain/tribe.types';
import { AgileStructureRoleConfigurationsTab } from '../../../role-configurations/components/AgileStructureRoleConfigurationsTab';
import type { AgileRoleConfigurationStructureReference } from '../../../role-configurations/domain/agileRoleConfiguration.types';
import { TribeGeneralTab } from './tabs/TribeGeneralTab';
import { TribeProcessesTab } from './tabs/TribeProcessesTab';
import { TribeResponsiblesTab } from './tabs/TribeResponsiblesTab';
import { TribeValidityTab } from './tabs/TribeValidityTab';
import { TribeAssignedPeopleTab } from './tabs/TribeAssignedPeopleTab';
import { TribeSquadsTab } from './tabs/TribeSquadsTab';
import type { GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';
import { OperationalAlerts } from '@/shared/ui/OperationalAlerts';
import { FullscreenFormHeader } from '@/shared/ui/FullscreenFormHeader';
import { Network } from 'lucide-react';

type TribeFormTab = 'general' | 'responsibles' | 'processes' | 'squads' | 'configurations' | 'assigned-people' | 'validity';

const ERROR_FIELDS_BY_TAB = {
  general: ['code', 'name', 'description', 'status', 'sponsorOrganizationUnit'],
  responsibles: ['owner'],
  processes: ['businessProcessIds'],
  squads: [],
  configurations: [],
  'assigned-people': [],
  validity: ['validity'],
} satisfies Record<TribeFormTab, readonly string[]>;

export function TribeForm({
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
  values: TribeFormValues;
  setValues: Dispatch<SetStateAction<TribeFormValues>>;
  isEditing: boolean;
  configurationContext?: AgileRoleConfigurationStructureReference;
  canManageConfigurations?: boolean;
  isCreate?: boolean;
  governedOperations?: GovernedOperationSummary[];
  pendingOperations?: GovernedOperationSummary[];
  errors: Record<string, string>;
}) {
  const permissions = useCatalogPermissions('AgileTribe');
  const canEditAttributes = isEditing && (isCreate ? permissions.create : permissions.update);
  const canReadAgileRoles = useResourcePermission('AgileRole.Read');
  return (
    <div className="flex flex-1 min-h-0 flex-col w-full h-full">
      <FullscreenFormHeader title={values.name || 'Tribe'} description="Dominio Agile, responsables, procesos y vigencia." icon={<Network size={20} />} />
      <Tabs<TribeFormTab>
        defaultValue="general"
        validationErrors={errors}
        errorFieldsByTab={ERROR_FIELDS_BY_TAB}
        className="h-full flex-1"
        contentClassName="h-full flex-1 min-h-0 flex flex-col"
      >
        <Tab name="general" label="Datos generales">
          <div className="flex flex-col gap-4">
            <TribeGeneralTab
              values={values}
              setValues={setValues}
              isEditing={canEditAttributes}
              errors={errors}
            />
            <OperationalAlerts governedOperations={governedOperations} pendingOperations={pendingOperations} />
          </div>
        </Tab>
        <Tab name="responsibles" label="Responsables">
          <TribeResponsiblesTab
            values={values}
            setValues={setValues}
            isEditing={canEditAttributes}
            errors={errors}
          />
        </Tab>
        <Tab name="processes" label="Procesos">
          <div className="flex flex-col flex-1 min-h-0 h-full">
            <TribeProcessesTab values={values} setValues={setValues} isEditing={canEditAttributes} />
          </div>
        </Tab>
        {configurationContext && (
          <Tab name="squads" label="Squads">
            <TribeSquadsTab tribeId={configurationContext.id} />
          </Tab>
        )}
        {configurationContext && canReadAgileRoles && (
          <Tab name="configurations" label="Roles Agile">
            <AgileStructureRoleConfigurationsTab
              structure={configurationContext}
              canManage={canManageConfigurations}
            />
          </Tab>
        )}
        {configurationContext && (
          <Tab name="assigned-people" label="Identidades">
            <TribeAssignedPeopleTab
              structure={configurationContext}
              canManage={isEditing}
            />
          </Tab>
        )}
        <Tab name="validity" label="Vigencia">
          <TribeValidityTab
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
