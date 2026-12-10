import { CreateDetailPanel } from '@/shared/ui/SplitLayout/CreateDetailPanel';
import type { PositionDetail } from '../domain/types/positionTypes';
import { usePositionCreateForm } from '../hooks/usePositionCreateForm';
import { PositionForm } from './PositionForm';
import { usePositionPermissions } from '../domain/positionPermissions';

export interface PositionCreateProps {
  onCancel: () => void;
  onCreated?: (item: PositionDetail) => void;
}

export function PositionCreate({ onCancel, onCreated }: PositionCreateProps) {
  const permissions = usePositionPermissions();
  const form = usePositionCreateForm(onCreated);

  return (
    <CreateDetailPanel
      onSave={form.handleSave}
      savePermissionDenied={form.savePermissionDenied}
      onCancel={onCancel}
      isSaving={form.isSaving}
      saveLabel="Crear"
    >
      <PositionForm
        isCreate={true}
        isEditing={permissions.create}
        canAddLaborRole={permissions.addLaborRole}
        canRemoveLaborRole={permissions.addLaborRole}
        formData={form.formData}
        setFormData={form.setFormData}
        errors={form.fieldErrors}
        reasonPolicy={form.reasonPolicy}
      />
    </CreateDetailPanel>
  );
}
