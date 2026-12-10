import { CreateDetailPanel } from '@/shared/ui/SplitLayout/CreateDetailPanel';
import { useOrganizationUnitTypeCreateForm } from '../hooks/useOrganizationUnitTypeCreateForm';
import type { OrganizationUnitTypeCreateProps } from '../types/organizationUnitType.types';
import { OrganizationUnitTypeForm } from './form/OrganizationUnitTypeForm';
import { useResourcePermission } from '@/features/auth/AuthContext';

export function OrganizationUnitTypeCreate({
  onCreated,
  onCancel,
}: OrganizationUnitTypeCreateProps) {
  const form = useOrganizationUnitTypeCreateForm(onCreated);
  const canCreate = useResourcePermission('OrganizationUnitType.Create');

  return (
    <CreateDetailPanel
      saveLabel="Crear"
      cancelLabel="Cancelar"
      isSaving={form.isSaving}
      canSave={canCreate}
      onSave={form.handleSave}
      onCancel={onCancel}
    >
      <OrganizationUnitTypeForm
        formData={form.formData}
        setFormData={form.setFormData}
        isEditing={canCreate}
        isCreate={true}
        reasonPolicy={form.reasonPolicy}
        errors={form.fieldErrors}
      />
    </CreateDetailPanel>
  );
}
