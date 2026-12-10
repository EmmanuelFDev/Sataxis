import {
  OrgUnitTypeListSelector,
  OrgUnitTypeDualListSelector,
} from '@/features/organization-unit-types';
import type { LabItemFormState } from '../../../types/labItem.types';

export interface LabOrgUnitTypesTabProps {
  formData: LabItemFormState;
  setFormData: React.Dispatch<React.SetStateAction<LabItemFormState>>;
  isEditing: boolean;
}

export function LabOrgUnitTypesTab({
  formData,
  setFormData,
  isEditing,
}: LabOrgUnitTypesTabProps) {
  const selectedTypeIds = formData.selectedOrgTypeIds ?? [];
  const selectedDualTypeIds = formData.selectedOrgTypeDualIds ?? [];

  return (
    <div className="flex flex-col gap-4 pt-0">
      <div className="flex flex-col gap-2">
        <h4 className="text-xs font-bold text-primary-color m-0">Selector Simple (Inline)</h4>
        <OrgUnitTypeListSelector
          pageSize={6}
          disabled={!isEditing}
          selectedIds={selectedTypeIds}
          onSelectionChange={(ids) => setFormData((prev) => ({ ...prev, selectedOrgTypeIds: ids }))}
        />
      </div>

      <div className="border-t border-soft" />

      <div className="flex flex-col gap-2">
        <h4 className="text-xs font-bold text-primary-color m-0">Selector Simple (Modal)</h4>
        <OrgUnitTypeListSelector
          withModal
          disabled={!isEditing}
          selectedIds={selectedTypeIds}
          onSelectionChange={(ids) => setFormData((prev) => ({ ...prev, selectedOrgTypeIds: ids }))}
        />
      </div>

      <div className="border-t border-soft" />

      <div className="flex flex-col gap-2">
        <h4 className="text-xs font-bold text-primary-color m-0">Selector Dual (Inline)</h4>
        <OrgUnitTypeDualListSelector
          pageSize={6}
          disabled={!isEditing}
          selectedIds={selectedDualTypeIds}
          onSelectionChange={(ids) => setFormData((prev) => ({ ...prev, selectedOrgTypeDualIds: ids }))}
        />
      </div>

      <div className="border-t border-soft" />

      <div className="flex flex-col gap-2">
        <h4 className="text-xs font-bold text-primary-color m-0">Selector Dual (Modal)</h4>
        <OrgUnitTypeDualListSelector
          withModal
          disabled={!isEditing}
          selectedIds={selectedDualTypeIds}
          onSelectionChange={(ids) => setFormData((prev) => ({ ...prev, selectedOrgTypeDualIds: ids }))}
        />
      </div>
    </div>
  );
}
