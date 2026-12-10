import type { Dispatch, SetStateAction } from 'react';
import { AgilePersonPicker } from '@/features/agile-governance/shared/components/AgilePersonPicker';
import { FormLayout } from '@/shared/ui/FormLayout';
import type { OwnedAgileStructureFormValues } from '../domain/ownedAgileStructureForm.types';

export function OwnedAgileStructureResponsiblesTab<T extends OwnedAgileStructureFormValues>({
  values,
  setValues,
  isEditing,
  errors,
  ownerLabel,
}: {
  values: T;
  setValues: Dispatch<SetStateAction<T>>;
  isEditing: boolean;
  errors: Record<string, string>;
  ownerLabel: string;
}) {
  return (
    <FormLayout>
      <FormLayout.Grid cols={1}>
        <FormLayout.Item label={ownerLabel} required error={errors.owner}>
          <AgilePersonPicker
            value={values.owner}
            onChange={owner => setValues(previous => ({ ...previous, owner }))}
            disabled={!isEditing}
            error={errors.owner}
            placeholder="Seleccionar responsable"
          />
        </FormLayout.Item>
      </FormLayout.Grid>
    </FormLayout>
  );
}
