import { OrgListSelector } from '@/features/organization-units';
import type { LabItemFormState } from '../../../types/labItem.types';

export interface LabOrgUnitsTabProps {
  formData: LabItemFormState;
  setFormData: React.Dispatch<React.SetStateAction<LabItemFormState>>;
  isEditing: boolean;
}

export function LabOrgUnitsTab({
  formData,
  setFormData,
  isEditing,
}: LabOrgUnitsTabProps) {
  return (
    <div className="flex flex-col gap-3 pt-0">
      <OrgListSelector
        pageSize={6}
        disabled={!isEditing}
        selectedIds={formData.selectedOrgIds}
        onSelectionChange={(ids) => setFormData((prev) => ({ ...prev, selectedOrgIds: ids }))}
      />
      <div className="border-t border-soft" />
      <OrgListSelector
        withModal
        disabled={!isEditing}
        selectedIds={formData.selectedOrgIds}
        onSelectionChange={(ids) => setFormData((prev) => ({ ...prev, selectedOrgIds: ids }))}
      />
    </div>
  );
}
