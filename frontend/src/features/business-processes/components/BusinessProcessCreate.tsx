import { CreateDetailPanel } from '@/shared/ui/SplitLayout/CreateDetailPanel';
import { useBusinessProcessCreateForm } from '../hooks/useBusinessProcessForm';
import type { BusinessProcessItem } from '../types/businessProcess.types';
import { BusinessProcessForm } from './BusinessProcessForm';
import { useResourcePermission } from '@/features/auth/AuthContext';

export function BusinessProcessCreate({ onCreated, onCancel }: {
  onCreated: (item: BusinessProcessItem) => void;
  onCancel: () => void;
}) {
  const form = useBusinessProcessCreateForm(onCreated);
  const canCreate = useResourcePermission('BusinessProcess.Create');
  return (
    <CreateDetailPanel saveLabel="Crear" cancelLabel="Cancelar" isSaving={form.isSaving} canSave={canCreate} onSave={form.handleSave} onCancel={onCancel}>
      <BusinessProcessForm formData={form.formData} setFormData={form.setFormData} isEditing={canCreate} isCreate errors={form.fieldErrors} />
    </CreateDetailPanel>
  );
}
