import type { Dispatch, SetStateAction } from 'react';
import { AgileValidityFormFields } from '@/features/agile-governance/shared/components/AgileValidityFormFields';
import { FormLayout } from '@/shared/ui/FormLayout';
import type { AgileRoleFormValues } from '../../domain/agileRole.types';

export function AgileRoleValidityTab({
  values,
  setValues,
  isEditing,
  error,
}: {
  values: AgileRoleFormValues;
  setValues: Dispatch<SetStateAction<AgileRoleFormValues>>;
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
