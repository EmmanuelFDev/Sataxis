import type { Dispatch, SetStateAction } from 'react';
import { AgileValidityFormFields } from '@/features/agile-governance/shared/components/AgileValidityFormFields';
import { FormLayout } from '@/shared/ui/FormLayout';
import type { TribeFormValues } from '../../domain/tribe.types';

export function TribeValidityTab({
  values,
  setValues,
  isEditing,
  error,
}: {
  values: TribeFormValues;
  setValues: Dispatch<SetStateAction<TribeFormValues>>;
  isEditing: boolean;
  error?: string;
}) {
  return (
    <FormLayout>
      <AgileValidityFormFields
        value={values.validity}
        onChange={validity => setValues(previous => ({ ...previous, validity }))}
        disabled={!isEditing}
        error={error}
      />
    </FormLayout>
  );
}
