import { PersonListSelector } from '@/features/persons';
import { PillGroup } from '@/shared/ui/FilterBar/PillGroup';
import { FormLayout } from '@/shared/ui/FormLayout';
import type { ListSelectorItem } from '@/shared/ui/ItemListSelector';
import type { Dispatch, SetStateAction } from 'react';
import { RESPONSIBLE_OWNER_FIELD_LABELS } from '../../../constants';
import type { ResponsibleRow } from '../../../domain/types/responsibleTypes';
import type { ResponsibleFormState } from '../../../hooks/useResponsibleEditForm';

export interface ResponsibleGeneralTabProps {
  row: ResponsibleRow;
  formData: ResponsibleFormState;
  setFormData: Dispatch<SetStateAction<ResponsibleFormState>>;
  isEditing: boolean;
  errors?: Record<string, string>;
}

export function ResponsibleGeneralTab({
  row,
  formData,
  setFormData,
  isEditing,
}: ResponsibleGeneralTabProps) {
  const originalPersonId = row.personId ? String(row.personId) : '';
  const isOriginalPerson = String(formData.personId || '') === originalPersonId;

  const initialSelectedItem: ListSelectorItem | undefined =
    row.hasOwner && row.personId
      ? {
        id: String(row.personId),
        name: row.personName || `Identidad #${row.personId}`,
        secondaryText: row.personEmail || undefined,
        category: 'Personal',
      }
      : undefined;

  const selectedItems =
    (!isEditing || isOriginalPerson) && initialSelectedItem
      ? [initialSelectedItem]
      : undefined;

  return (
    <div className="flex flex-col gap-6">
      {/* Propiedades descriptivas de la entidad de destino */}
      <div className="flex flex-col items-start pb-4 border-b border-soft">
        <PillGroup
          minimal
          gap="gap-x-0 gap-y-0.5"
          groups={{
            id: 'assignment-properties',
            name: 'Propiedades:',
            options: [
              {
                value: 'scope',
                label: `Alcance: ${row.scope}`,
              },
              ...(row.technicalPlatformName
                ? [
                  {
                    value: 'technicalPlatformName',
                    label: `Plataforma: ${row.technicalPlatformName}`,
                  },
                ]
                : []),
              {
                value: 'objectCode',
                label: `Código: ${row.objectCode || '-'}`,
              },

              {
                value: 'responsible',
                label: `Responsable Actual: ${row.personName}`,
              },
              {
                value: 'ownerField',
                label: `Tipo: ${RESPONSIBLE_OWNER_FIELD_LABELS[row.ownerField] ?? row.responsibility}`,
              },
            ],
            value: '',
          }}
        />
      </div>

      <FormLayout>

        <div className="w-full">
          <PersonListSelector
            maxSelections={1}
            title="Identidad Responsable"
            disabled={!isEditing}
            selectedIds={formData.personId ? [String(formData.personId)] : []}
            selectedItems={selectedItems}
            onSelectionChange={(ids) =>
              setFormData((prev) => ({ ...prev, personId: ids[0] ?? '' }))
            }
          />
        </div>
      </FormLayout>
    </div >
  );
}
