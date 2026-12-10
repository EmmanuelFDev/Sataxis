import { useState } from 'react';
import { EditableDetailPanel } from '@/shared/ui/SplitLayout/EditableDetailPanel';
import { useResponsibleEditForm } from '../hooks/useResponsibleEditForm';
import type { ResponsibleRow } from '../domain/types/responsibleTypes';
import { ResponsibleForm } from './form/ResponsibleForm';

export interface ResponsibleEditProps {
  item: ResponsibleRow;
  canEdit: boolean;
  isEditing?: boolean;
  onIsEditingChange?: (isEditing: boolean) => void;
  onSuccess?: () => void;
}

export function ResponsibleEdit({
  item,
  canEdit,
  isEditing,
  onIsEditingChange,
  onSuccess,
}: ResponsibleEditProps) {
  const [activeTab, setActiveTab] = useState<string>('general');
  const form = useResponsibleEditForm(item, { isEditing, onIsEditingChange });

  const handleSave = async () => {
    if (!canEdit) return false;
    const success = await form.handleSave();
    if (success) {
      onSuccess?.();
    }
    return success;
  };

  return (
    <EditableDetailPanel
      item={item}
      canEdit={canEdit}
      isEditing={form.isEditing}
      onIsEditingChange={form.setIsEditing}
      title={<></>}
      isSaving={form.isSaving}
      onSave={handleSave}
      onCancel={form.handleCancel}
    >
      {({ isEditing: activeEditing }) => (
        <ResponsibleForm
          row={item}
          formData={form.formData}
          setFormData={form.setFormData}
          isEditing={activeEditing}
          activeTab={activeTab}
          onActiveTabChange={setActiveTab}
          errors={form.fieldErrors}
        />
      )}
    </EditableDetailPanel>
  );
}
