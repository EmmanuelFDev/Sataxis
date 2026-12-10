import type { Dispatch, SetStateAction } from 'react';
import { AgileValidityFormFields } from '@/features/agile-governance/shared/components/AgileValidityFormFields';
import { FormLayout } from '@/shared/ui/FormLayout';
import type { AgileRoleConfigurationFormValues } from '../../domain/agileRoleConfiguration.types';

export function AgileRoleConfigurationValidityTab({
  values,
  setValues,
  isEditing,
  error,
}: {
  values: AgileRoleConfigurationFormValues;
  setValues: Dispatch<SetStateAction<AgileRoleConfigurationFormValues>>;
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
