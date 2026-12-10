import type { EntityId } from '@/shared/entityId';
import type { PersonFormValues } from '@/features/persons/form/domain/personFormTypes';
import { PersonAdditionalLaborRolesSection } from './PersonAdditionalLaborRolesSection';

export interface PersonLaborRolesTabProps {
  personId?: EntityId | null;
  formData: PersonFormValues;
  setFormData: React.Dispatch<React.SetStateAction<PersonFormValues>>;
  isEditing: boolean;
  isCreate?: boolean;
  enabled?: boolean;
}

export function PersonLaborRolesTab({
  personId,
  formData,
  setFormData,
  isEditing,
  isCreate = false,
  enabled = true,
}: PersonLaborRolesTabProps) {
  const disabled = !isEditing && !isCreate;

  return (
    <div className="flex h-full min-h-0 flex-1 flex-col">
      <PersonAdditionalLaborRolesSection
        personId={personId}
        formData={formData}
        setFormData={setFormData}
        isCreate={isCreate}
        disabled={disabled}
        enabled={enabled}
      />
    </div>
  );
}

export default PersonLaborRolesTab;
