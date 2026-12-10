import { CreateDetailPanel } from '@/shared/ui/SplitLayout/CreateDetailPanel';
import { useAgileRoleConfigurationCreateForm } from '../hooks/useAgileRoleConfigurationForm';
import { AgileRoleConfigurationForm } from './AgileRoleConfigurationForm';

export function AgileRoleConfigurationCreate({ onCreated, onCancel }: {
  onCreated: () => void;
  onCancel: () => void;
}) {
  const form = useAgileRoleConfigurationCreateForm(onCreated);
  return (
    <CreateDetailPanel
      saveLabel="Crear"
      cancelLabel="Cancelar"
      isSaving={form.isSaving}
      savePermissionDenied={form.savePermissionDenied}
      onSave={form.handleSave}
      onCancel={onCancel}
    >
      <AgileRoleConfigurationForm
        values={form.formData}
        setValues={form.setFormData}
        isEditing
        isCreate
        errors={form.fieldErrors}
      />
    </CreateDetailPanel>
  );
}
