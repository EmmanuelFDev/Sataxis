import type { Dispatch, SetStateAction } from 'react';
import { Tab, Tabs } from '@/shared/ui/Tabs/Tabs';
import type { AgileRoleFormValues } from '../domain/agileRole.types';
import type { AgileEntityReference, AgileStatus } from '../../shared/domain/agileCommon.types';
import { AgileRoleGeneralTab } from './tabs/AgileRoleGeneralTab';
import { AgileRoleConfigurationsTab } from './AgileRoleConfigurationsTab';
import { AgileRoleAssignedPeopleTab } from './tabs/AgileRoleAssignedPeopleTab';
import { AgileRoleValidityTab } from './tabs/AgileRoleValidityTab';
import type { GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';
import { OperationalAlerts } from '@/shared/ui/OperationalAlerts';
import { FullscreenFormHeader } from '@/shared/ui/FullscreenFormHeader';
import { BadgeCheck } from 'lucide-react';

type AgileRoleFormTab = 'general' | 'configurations' | 'assigned-people' | 'validity';

const ERROR_FIELDS_BY_TAB = {
  general: ['code', 'name', 'description', 'status'],
  configurations: [],
  'assigned-people': [],
  validity: ['validity'],
} satisfies Record<AgileRoleFormTab, readonly string[]>;

export function AgileRoleForm({
  values,
  setValues,
  isEditing,
  isCreate,
  canSelectStatus,
  role,
  canManageConfigurations = false,
  governedOperations = [],
  pendingOperations,
  errors,
}: {
  values: AgileRoleFormValues;
  setValues: Dispatch<SetStateAction<AgileRoleFormValues>>;
  isEditing: boolean;
  isCreate: boolean;
  canSelectStatus?: (status: AgileStatus) => boolean;
  role?: AgileEntityReference;
  canManageConfigurations?: boolean;
  governedOperations?: GovernedOperationSummary[];
  pendingOperations?: GovernedOperationSummary[];
  errors: Record<string, string>;
}) {
  return (
    <div className="flex flex-1 min-h-0 flex-col w-full h-full">
      <FullscreenFormHeader
        title={values.name || 'Rol Agile'}
        description="Responsabilidades ágiles reutilizables en la estructura."
        icon={<BadgeCheck size={20} />}
      />
      <Tabs<AgileRoleFormTab>
        defaultValue="general"
        validationErrors={errors}
        errorFieldsByTab={ERROR_FIELDS_BY_TAB}
        className="h-full flex-1"
        contentClassName="h-full flex-1 min-h-0 flex flex-col"
      >
        <Tab name="general" label="Datos generales">
          <div className="flex flex-col gap-4">
            <AgileRoleGeneralTab
              values={values}
              setValues={setValues}
              isEditing={isEditing}
              isCreate={isCreate}
              canSelectStatus={canSelectStatus}
              errors={errors}
            />
            <OperationalAlerts governedOperations={governedOperations} pendingOperations={pendingOperations} />
          </div>
        </Tab>
        {!isCreate && role && (
          <Tab name="configurations" label="Incluido en">
            <AgileRoleConfigurationsTab
              role={role}
              canManage={canManageConfigurations}
            />
          </Tab>
        )}
        {!isCreate && role && (
          <Tab name="assigned-people" label="Asignaciones">
            <AgileRoleAssignedPeopleTab
              role={role}
              canManage={canManageConfigurations}
            />
          </Tab>
        )}
        <Tab name="validity" label="Vigencia">
          <AgileRoleValidityTab
            values={values}
            setValues={setValues}
            isEditing={isEditing}
            error={errors.validity}
          />
        </Tab>
      </Tabs>
    </div>
  );
}
