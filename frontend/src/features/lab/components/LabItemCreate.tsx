import { CreateDetailPanel } from '@/shared/ui/SplitLayout/CreateDetailPanel';
import { useLabItemCreateForm } from '../hooks/useLabItemCreateForm';
import type { LabItemCreateProps } from '../types/labItem.types';
import { LabItemForm } from './form/LabItemForm';

export function LabItemCreate({
  onCreated,
  onCancel,
}: LabItemCreateProps) {
  const form = useLabItemCreateForm(onCreated);

  return (
    <CreateDetailPanel
      saveLabel="Crear Tarea"
      cancelLabel="Cancelar"
      isSaving={form.isSaving}
      onSave={form.handleSave}
      onCancel={onCancel}
    >
      <LabItemForm
        formData={form.formData}
        setFormData={form.setFormData}
        isEditing={true}
        isCreate={true}
      />
    </CreateDetailPanel>
  );
}
