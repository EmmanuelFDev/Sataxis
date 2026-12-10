import { PersonDualListSelector } from '@/features/persons';
import type { LabItemFormState } from '../../../types/labItem.types';

export interface LabDualTeamTabProps {
  formData: LabItemFormState;
  setFormData: React.Dispatch<React.SetStateAction<LabItemFormState>>;
  isEditing: boolean;
}

export function LabDualTeamTab({
  formData,
  setFormData,
  isEditing,
}: LabDualTeamTabProps) {
  return (
    <div className="flex flex-col gap-4 pt-0">
      <PersonDualListSelector
        disabled={!isEditing}
        selectedIds={formData.selectedDualIds}
        onSelectionChange={(ids) => setFormData((prev) => ({ ...prev, selectedDualIds: ids }))}
      />
      <div className="border-t border-soft" />
      <PersonDualListSelector
        withModal
        disabled={!isEditing}
        selectedIds={formData.selectedDualIds}
        onSelectionChange={(ids) => setFormData((prev) => ({ ...prev, selectedDualIds: ids }))}
      />
    </div>
  );
}
