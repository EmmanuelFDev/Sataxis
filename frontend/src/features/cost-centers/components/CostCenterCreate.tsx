import { CreateDetailPanel } from '@/shared/ui/SplitLayout/CreateDetailPanel';
import type { CostCenterCreateProps } from '../domain/costCenterTypes';
import { useCostCenterCreateForm } from '../hooks/useCostCenterCreateForm';
import { CostCenterForm } from './CostCenterForm';
import { useResourcePermission } from '@/features/auth/AuthContext';

export function CostCenterCreate({ onCreated, onCancel }: CostCenterCreateProps) {
  const form = useCostCenterCreateForm(onCreated);
  const canCreate = useResourcePermission('CostCenter.Create');

  return (
    <CreateDetailPanel
      saveLabel="Crear"
      cancelLabel="Cancelar"
      isSaving={form.isSaving}
      canSave={canCreate}
      onSave={form.handleSave}
      onCancel={onCancel}
    >
      <CostCenterForm
        formData={form.formData}
        setFormData={form.setFormData}
        isEditing={canCreate}
        isSaving={form.isSaving}
        errors={form.fieldErrors}
        reasonPolicy={form.reasonPolicy}
      />
    </CreateDetailPanel>
  );
}
