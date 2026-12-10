import { useCallback } from 'react';
import { CreateDetailPanel } from '@/shared/ui/SplitLayout/CreateDetailPanel';
import type { LaborRoleDetail } from '../domain/laborRoleTypes';
import { useLaborRoleCreateForm } from '../hooks/useLaborRoleCreateForm';
import { useLaborRoleExecutionPolicy } from '../hooks/useLaborRoleExecutionPolicy';
import { useLaborRoleTechnicalComposition } from '../hooks/useLaborRoleTechnicalComposition';
import { LaborRoleForm } from './LaborRoleForm';
import { useResourcePermission } from '@/features/auth/AuthContext';

export interface LaborRoleCreateProps {
  onCancel: () => void;
  onCreated?: (item: LaborRoleDetail) => void;
}

export function LaborRoleCreate({ onCancel, onCreated }: LaborRoleCreateProps) {
  const form = useLaborRoleCreateForm(onCreated);
  const canCreate = useResourcePermission('LaborRole.Create');
  const executionPolicy = useLaborRoleExecutionPolicy('Create');

  const handleCompositionChange = useCallback(
    (roleIds: string[], permissionIds: string[]) => {
      form.setFormData((prev) => ({
        ...prev,
        technicalRoleIds: roleIds,
        technicalPermissionIds: permissionIds,
      }));
    },
    [form],
  );

  const composition = useLaborRoleTechnicalComposition({
    onCompositionChange: handleCompositionChange,
  });

  const handleSave = useCallback(async () => {
    if (!executionPolicy.isReady) return false;
    return form.handleSave();
  }, [executionPolicy.isReady, form]);

  return (
    <CreateDetailPanel
      onSave={handleSave}
      savePermissionDenied={form.savePermissionDenied}
      onCancel={onCancel}
      isSaving={form.isSaving || executionPolicy.isLoading}
      fillAvailableHeight
    >
      <LaborRoleForm
        isCreate={true}
        isEditing={canCreate}
        formData={form.formData}
        setFormData={form.setFormData}
        errors={form.fieldErrors}
        technicalRoles={composition.technicalRoles}
        technicalPermissions={composition.technicalPermissions}
        onRolesChange={composition.replaceTechnicalRoles}
        onPermissionsChange={composition.replaceTechnicalPermissions}
      />
    </CreateDetailPanel>
  );
}
