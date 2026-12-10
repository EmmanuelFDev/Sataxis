import { useState } from 'react';
import { PersonListSelector } from '@/features/persons';
import type { LabItemFormState } from '../../../types/labItem.types';

export interface LabTeamTabProps {
  formData: LabItemFormState;
  setFormData: React.Dispatch<React.SetStateAction<LabItemFormState>>;
  isEditing: boolean;
}

export function LabTeamTab({
  formData,
  setFormData,
  isEditing,
}: LabTeamTabProps) {
  const [singlePersonId, setSinglePersonId] = useState<string[]>(
    formData.selectedPeopleIds.slice(0, 1)
  );

  return (
    <div className="flex flex-col gap-6 pt-0">
      {/* 1. Modo Modal Selección Única (Límite maxSelections={1}) */}
      <div className="flex flex-col gap-2">
        <span className="text-xs font-semibold text-secondary-color uppercase tracking-wider">
          1. Modal - Selección Única (maxSelections=1)
        </span>
        <PersonListSelector
          maxHeight="max-h-[250px]"
          withModal
          maxSelections={1}
          title="Responsable Único"
          disabled={!isEditing}
          selectedIds={singlePersonId}
          onSelectionChange={setSinglePersonId}
        />
      </div>

      <div className="border-t border-soft" />

      {/* 2. Modo Modal Selección Múltiple (Sin límite) */}
      <div className="flex flex-col gap-2">
        <span className="text-xs font-semibold text-secondary-color uppercase tracking-wider">
          2. Modal - Selección Múltiple (Equipo / Miembros)
        </span>
        <PersonListSelector
          withModal
          groupByCategory={true}
          title="Miembros del Equipo"
          disabled={!isEditing}
          selectedIds={formData.selectedPeopleIds}
          onSelectionChange={(ids) => setFormData((prev) => ({ ...prev, selectedPeopleIds: ids }))}
        />
      </div>

      <div className="border-t border-soft" />

      {/* 3. Modo Inline Selección Única */}
      <div className="flex flex-col gap-2">
        <span className="text-xs font-semibold text-secondary-color uppercase tracking-wider">
          3. Inline - Selección Única (maxSelections=1)
        </span>
        <PersonListSelector
          maxSelections={1}
          title="Seleccionar Responsable (Inline)"
          maxHeight="max-h-[260px]"
          pageSize={6}
          disabled={!isEditing}
          selectedIds={singlePersonId}
          onSelectionChange={setSinglePersonId}
        />
      </div>
    </div>
  );
}
