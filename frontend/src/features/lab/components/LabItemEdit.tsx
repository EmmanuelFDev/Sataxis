import { useState } from 'react';
import { EditableDetailPanel } from '@/shared/ui/SplitLayout/EditableDetailPanel';
import { useLabItemUpdateForm } from '../hooks/useLabItemUpdateForm';
import type { LabItemEditProps } from '../types/labItem.types';
import { LabItemForm } from './form/LabItemForm';

export function LabItemEdit({
  item,
  isEditing,
  onIsEditingChange,
  onDelete,
}: LabItemEditProps) {
  const [activeTab, setActiveTab] = useState<string>('detalles');
  const form = useLabItemUpdateForm(item, {
    isEditing,
    onIsEditingChange,
  });

  const handleSave = async () => {
    const success = await form.handleSave();
    return success;
  };

  const handleCancel = async () => {
    const allowed = await form.handleCancel();
    return allowed;
  };

  return (
    <EditableDetailPanel
      item={item}
      isEditing={form.isEditing}
      onIsEditingChange={form.setIsEditing}
      title={<></>}
      isSaving={form.isSaving}
      onSave={handleSave}
      onCancel={handleCancel}
      onDelete={onDelete}
    >
      {({ isEditing: activeEditing }) => (
        <LabItemForm
          formData={form.formData}
          setFormData={form.setFormData}
          isEditing={activeEditing}
          itemId={item.id}
          activeTab={activeTab}
          onActiveTabChange={setActiveTab}
        />
      )}
    </EditableDetailPanel>
  );
}
