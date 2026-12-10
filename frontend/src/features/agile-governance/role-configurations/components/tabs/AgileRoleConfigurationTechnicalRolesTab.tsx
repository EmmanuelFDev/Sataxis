import type { Dispatch, SetStateAction } from 'react';
import { TechnicalRoleListSelector } from '@/features/catalog/TechnicalRoleListSelector';
import type { AgileRoleConfigurationFormValues } from '../../domain/agileRoleConfiguration.types';

export function AgileRoleConfigurationTechnicalRolesTab({
  values,
  setValues,
  isEditing,
}: {
  values: AgileRoleConfigurationFormValues;
  setValues: Dispatch<SetStateAction<AgileRoleConfigurationFormValues>>;
  isEditing: boolean;
}) {
  return (
    <div className="flex flex-col gap-3 flex-1 min-h-0 h-full">
      <TechnicalRoleListSelector
        selectedItems={values.technicalRoles}
        onSelectionChange={technicalRoles => setValues(previous => ({ ...previous, technicalRoles }))}
        disabled={!isEditing}
        listMode="dual"
        maxHeight={'auto'}
      />
    </div>
  );
}
