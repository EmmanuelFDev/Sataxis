import type { Dispatch, SetStateAction } from 'react';
import { AgilePersonPicker } from '@/features/agile-governance/shared/components/AgilePersonPicker';
import { FormLayout } from '@/shared/ui/FormLayout';
import type { TribeFormValues } from '../../domain/tribe.types';

export function TribeResponsiblesTab({
  values,
  setValues,
  isEditing,
  errors,
}: {
  values: TribeFormValues;
  setValues: Dispatch<SetStateAction<TribeFormValues>>;
  isEditing: boolean;
  errors: Record<string, string>;
}) {
  return (
    <FormLayout>
      <FormLayout.Grid cols={1}>
        <FormLayout.Item label="Responsable de la Tribe" required error={errors.owner}>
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
