import React from 'react';
import { TechnicalPermissionListSelector } from '@/features/catalog/TechnicalPermissionListSelector';
import { TechnicalRoleListSelector } from '@/features/catalog/TechnicalRoleListSelector';
import type { TechnicalAccessItem } from '@/features/catalog/technicalAccessTypes';
import type { LaborRoleDetail, LaborRoleFormValues } from '../domain/laborRoleTypes';

export interface LaborRoleCompositionTabProps {
  technicalRoles: TechnicalAccessItem[];
  technicalPermissions: TechnicalAccessItem[];
  onRolesChange: (items: TechnicalAccessItem[]) => void;
  onPermissionsChange: (items: TechnicalAccessItem[]) => void;
  isEditing: boolean;
  detail?: LaborRoleDetail | null;
  withModal?: boolean;
  layout?: 'col' | 'row';
  formData: LaborRoleFormValues;
  setFormData: React.Dispatch<React.SetStateAction<LaborRoleFormValues>>;
  listMode?: 'flat' | 'dual';
}

export function LaborRoleCompositionTab({
  technicalRoles,
  technicalPermissions,
  onRolesChange,
  onPermissionsChange,
  isEditing,
  detail,
  withModal = false,
  layout = 'row',
  listMode = 'flat',
}: LaborRoleCompositionTabProps) {
  const isModelLocked = Boolean(detail?.deletionPending || detail?.modelChangePending);
  const readOnly = !isEditing || isModelLocked;

  // 'col' = apilados verticalmente (uno abajo del otro)
  // 'row' = lado a lado horizontalmente (uno al lado del otro)
  const containerClasses =
    layout === 'col'
      ? 'flex flex-col gap-4 pt-2'
      : 'grid grid-cols-1 gap-4 pt-2 xl:grid-cols-2';

  return (
    <div className={containerClasses}>

      <TechnicalRoleListSelector
        selectedItems={technicalRoles}
        onSelectionChange={onRolesChange}
        readOnly={readOnly}
        disabledIds={detail?.technicalRoleRemovalPendingIds}
        withModal={withModal}
        listMode={listMode}
      />

      <TechnicalPermissionListSelector
        selectedItems={technicalPermissions}
        onSelectionChange={onPermissionsChange}
        readOnly={readOnly}
        disabledIds={detail?.technicalPermissionRemovalPendingIds}
        withModal={withModal}
        listMode={listMode}
      />

    </div>
  );
}
