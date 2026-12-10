import type { Dispatch, SetStateAction } from 'react';
import { Tab, Tabs } from '@/shared/ui/Tabs/Tabs';
import type { AgileRoleConfigurationFormValues } from '../domain/agileRoleConfiguration.types';
import { AgileRoleConfigurationGeneralTab } from './tabs/AgileRoleConfigurationGeneralTab';
import { AgileRoleConfigurationTechnicalPermissionsTab } from './tabs/AgileRoleConfigurationTechnicalPermissionsTab';
import { AgileRoleConfigurationTechnicalRolesTab } from './tabs/AgileRoleConfigurationTechnicalRolesTab';
import { AgileRoleConfigurationValidityTab } from './tabs/AgileRoleConfigurationValidityTab';
import type { GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';
import { OperationalAlerts } from '@/shared/ui/OperationalAlerts';
import { AgileRoleConfigurationAssignedIdentitiesTab } from './tabs/AgileRoleConfigurationAssignedIdentitiesTab';
import { FullscreenFormHeader } from '@/shared/ui/FullscreenFormHeader';
import { Settings2 } from 'lucide-react';
import { useAgileConfigurationPermissions } from '../../shared/hooks/useAgileConfigurationPermissions';
import { useResourcePermission } from '@/features/auth/AuthContext';
import type { AgileStatus } from '../../shared/domain/agileCommon.types';

type AgileRoleConfigurationFormTab =
  | 'general'
  | 'technical-roles'
  | 'technical-permissions'
  | 'assigned-identities'
  | 'validity';

const ERROR_FIELDS_BY_TAB = {
  general: ['structureType', 'structure', 'agileRole', 'status'],
  'technical-roles': ['technicalRoles', 'technicalRoleIds'],
  'technical-permissions': ['technicalPermissions', 'technicalPermissionIds'],
  'assigned-identities': [],
  validity: ['validity'],
} satisfies Record<AgileRoleConfigurationFormTab, readonly string[]>;

export function AgileRoleConfigurationForm({
  values,
  setValues,
  isEditing,
  isCreate,
  lockAgileRole = false,
  lockStructure = false,
  baselineStatus,
  governedOperations = [],
  pendingOperations,
  errors,
}: {
  values: AgileRoleConfigurationFormValues;
  setValues: Dispatch<SetStateAction<AgileRoleConfigurationFormValues>>;
  isEditing: boolean;
  isCreate: boolean;
  lockAgileRole?: boolean;
  lockStructure?: boolean;
  baselineStatus?: AgileStatus;
  governedOperations?: GovernedOperationSummary[];
  pendingOperations?: GovernedOperationSummary[];
  errors: Record<string, string>;
}) {
  const permissions = useAgileConfigurationPermissions();
  const canReadPersons = useResourcePermission('Person.Read');
  const canReadRoles = useResourcePermission('TechnicalRole.Read');
  const canReadPermissions = useResourcePermission('TechnicalPermission.Read');
  const editing = isEditing && (!isCreate || permissions.create);
  return (
    <div className="flex flex-1 min-h-0 flex-col w-full h-full">
      <FullscreenFormHeader
        title={values.agileRole?.name || 'Configuración de Rol Agile'}
        description={values.structure?.name
          ? `Configuración técnica en ${values.structure.name}.`
          : 'Acceso técnico derivado para una estructura Agile.'}
        icon={<Settings2 size={20} />}
      />
      <Tabs<AgileRoleConfigurationFormTab>
        defaultValue="general"
        validationErrors={errors}
        errorFieldsByTab={ERROR_FIELDS_BY_TAB}
        className="h-full flex-1"
        contentClassName="h-full flex-1 min-h-0 flex flex-col"
      >
        <Tab name="general" label="Datos generales">
          <div className="flex flex-col gap-4">
            <AgileRoleConfigurationGeneralTab
              values={values}
              setValues={setValues}
              isEditing={editing}
              isCreate={isCreate}
              lockAgileRole={lockAgileRole}
              lockStructure={lockStructure}
              canSelectStatus={status => isCreate || status === baselineStatus
                || (status === 'Activo' ? permissions.activate : permissions.deactivate)}
              errors={errors}
            />
            <OperationalAlerts governedOperations={governedOperations} pendingOperations={pendingOperations} />
          </div>
        </Tab>
        <Tab name="technical-roles" label="Roles técnicos" hidden={!canReadRoles}>
          <AgileRoleConfigurationTechnicalRolesTab
            values={values}
            setValues={setValues}
            isEditing={editing && permissions.composition}
          />
        </Tab>
        <Tab name="technical-permissions" label="Permisos técnicos" hidden={!canReadPermissions}>
          <AgileRoleConfigurationTechnicalPermissionsTab
            values={values}
            setValues={setValues}
            isEditing={editing && permissions.composition}
          />
        </Tab>
        <Tab
          name="assigned-identities"
          label="Asignaciones"
          hidden={isCreate || !values.agileRole || !values.structure || !canReadPersons}
        >
          {values.agileRole && values.structure && (
            <AgileRoleConfigurationAssignedIdentitiesTab
              agileRoleId={values.agileRole.id}
              structureType={values.structureType}
              structureId={values.structure.id}
            />
          )}
        </Tab>
        <Tab name="validity" label="Vigencia">
          <AgileRoleConfigurationValidityTab
            values={values}
            setValues={setValues}
            isEditing={editing && (isCreate || permissions.validity)}
            error={errors.validity}
          />
        </Tab>
      </Tabs>
    </div>
  );
}
