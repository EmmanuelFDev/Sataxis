import type { Dispatch, SetStateAction } from 'react';
import { TechnicalPermissionListSelector } from '@/features/catalog/TechnicalPermissionListSelector';
import type { AgileRoleConfigurationFormValues } from '../../domain/agileRoleConfiguration.types';

export function AgileRoleConfigurationTechnicalPermissionsTab({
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
      <TechnicalPermissionListSelector
        selectedItems={values.technicalPermissions}
        onSelectionChange={technicalPermissions => setValues(previous => ({
          ...previous,
          technicalPermissions,
        }))}
        disabled={!isEditing}
        listMode="dual"
        maxHeight={'auto'}
      />
    </div>
  );
}
