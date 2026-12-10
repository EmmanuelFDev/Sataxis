import { CreateDetailPanel } from '@/shared/ui/SplitLayout/CreateDetailPanel';
import { useAgileRoleCreateForm } from '../hooks/useAgileRoleForm';
import { AgileRoleForm } from './AgileRoleForm';

export function AgileRoleCreate({ onCreated, onCancel }: {
  onCreated: () => void;
  onCancel: () => void;
}) {
  const form = useAgileRoleCreateForm(onCreated);
  return (
    <CreateDetailPanel
      saveLabel="Crear"
      cancelLabel="Cancelar"
      isSaving={form.isSaving}
      savePermissionDenied={form.savePermissionDenied}
      onSave={form.handleSave}
      onCancel={onCancel}
    >
      <AgileRoleForm
        values={form.formData}
        setValues={form.setFormData}
        isEditing={!form.savePermissionDenied}
        isCreate
        errors={form.fieldErrors}
      />
    </CreateDetailPanel>
  );
}
