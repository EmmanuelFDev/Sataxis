import type { Dispatch, SetStateAction } from 'react';
import { AgileValidityFormFields } from '@/features/agile-governance/shared/components/AgileValidityFormFields';
import { FormLayout } from '@/shared/ui/FormLayout';
import type { SquadFormValues } from '../../domain/squad.types';

export function SquadValidityTab({
  values,
  setValues,
  isEditing,
  error,
}: {
  values: SquadFormValues;
  setValues: Dispatch<SetStateAction<SquadFormValues>>;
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
