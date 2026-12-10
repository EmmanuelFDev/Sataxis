import type { Dispatch, SetStateAction } from 'react';
import { CustomSelect } from '@/components/ui/selects/CustomSelect';
import { AgileRolePicker } from '@/features/agile-governance/shared/components/AgileRolePicker';
import { AgileStatusField } from '@/features/agile-governance/shared/components/AgileStatusField';
import type { AgileStatus } from '../../../shared/domain/agileCommon.types';
import { AgileStructurePicker } from '@/features/agile-governance/shared/components/AgileStructurePicker';
import { AGILE_STRUCTURE_KINDS } from '@/features/agile-governance/shared/domain/agileStructureKind';
import { FormLayout } from '@/shared/ui/FormLayout';
import type { AgileRoleConfigurationFormValues } from '../../domain/agileRoleConfiguration.types';

export function AgileRoleConfigurationGeneralTab({
  values,
  setValues,
  isEditing,
  isCreate,
  lockAgileRole,
  lockStructure,
  errors,
  canSelectStatus,
}: {
  values: AgileRoleConfigurationFormValues;
  setValues: Dispatch<SetStateAction<AgileRoleConfigurationFormValues>>;
  isEditing: boolean;
  isCreate: boolean;
  lockAgileRole: boolean;
  lockStructure: boolean;
  errors: Record<string, string>;
  canSelectStatus?: (status: AgileStatus) => boolean;
}) {
  return (
    <FormLayout>
      <FormLayout.Grid cols={2}>
        <FormLayout.Item label="Tipo de estructura" required error={errors.structureType}>
          <CustomSelect
            name="structureType"
            value={values.structureType}
            disabled={!isEditing || !isCreate || lockStructure}
            error={errors.structureType}
            size="full"
            options={AGILE_STRUCTURE_KINDS.map(value => ({ value, label: value }))}
            onChange={event => setValues(previous => ({
              ...previous,
              structureType: event.target.value as AgileRoleConfigurationFormValues['structureType'],
              structure: null,
            }))}
          />
        </FormLayout.Item>
        <FormLayout.Item label="Estructura" required error={errors.structure}>
          <AgileStructurePicker
            kind={values.structureType}
            value={values.structure}
            onChange={structure => setValues(previous => ({ ...previous, structure }))}
            disabled={!isEditing || !isCreate || lockStructure}
            error={errors.structure}
          />
        </FormLayout.Item>
      </FormLayout.Grid>
      <FormLayout.Grid cols={2}>
        <FormLayout.Item label="Rol Agile" required error={errors.agileRole}>
          <AgileRolePicker
            value={values.agileRole}
            onChange={agileRole => setValues(previous => ({ ...previous, agileRole }))}
            disabled={!isEditing || !isCreate || lockAgileRole}
            error={errors.agileRole}
          />
        </FormLayout.Item>
        <AgileStatusField
          values={values}
          setValues={setValues}
          isEditing={isEditing}
          canSelectStatus={canSelectStatus}
          error={errors.status}
        />
      </FormLayout.Grid>
    </FormLayout>
  );
}
