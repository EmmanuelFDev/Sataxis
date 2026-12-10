import React from 'react';
import type { EntityId } from '@/shared/entityId';
import type { PersonFormValues } from '@/features/persons/form/domain/personFormTypes';
import { PersonOrganizationalAssignmentsSection } from './PersonOrganizationalAssignmentsSection';

export interface PersonOrganizationTabProps {
  personId?: EntityId | null;
  formData: PersonFormValues;
  setFormData: React.Dispatch<React.SetStateAction<PersonFormValues>>;
  isEditing: boolean;
  isCreate?: boolean;
  enabled?: boolean;
  canCancelPlans?: boolean;
}

export function PersonOrganizationTab({
  personId,
  formData,
  setFormData,
  isEditing,
  isCreate = false,
  enabled = true,
  canCancelPlans = false,
}: PersonOrganizationTabProps) {
  const disabled = !isEditing && !isCreate;

  return (
    <div className="flex h-full min-h-0 flex-1 flex-col">
      <PersonOrganizationalAssignmentsSection
        personId={personId}
        formData={formData}
        setFormData={setFormData}
        isCreate={isCreate}
        disabled={disabled}
        canCancelPlans={canCancelPlans}
        enabled={enabled}
      />
    </div>
  );
}

export default PersonOrganizationTab;
