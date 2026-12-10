import type { Dispatch, SetStateAction } from 'react';
import { Textarea } from '@/components/ui/textarea';
import { AgileIdentityFields } from '@/features/agile-governance/shared/components/AgileIdentityFields';
import { AgileStatusField } from '@/features/agile-governance/shared/components/AgileStatusField';
import { FormLayout } from '@/shared/ui/FormLayout';
import type { AgileRoleFormValues } from '../../domain/agileRole.types';
import type { AgileStatus } from '../../../shared/domain/agileCommon.types';

export function AgileRoleGeneralTab({
  values,
  setValues,
  isEditing,
  isCreate,
  canSelectStatus,
  errors,
}: {
  values: AgileRoleFormValues;
  setValues: Dispatch<SetStateAction<AgileRoleFormValues>>;
  isEditing: boolean;
  isCreate: boolean;
  canSelectStatus?: (status: AgileStatus) => boolean;
  errors: Record<string, string>;
}) {
  return (
    <FormLayout>
      <AgileIdentityFields
        values={values}
        setValues={setValues}
        isEditing={isEditing}
        canEditCode={isEditing && isCreate}
        errors={errors}
      />
      <FormLayout.Grid cols={2}>
        <AgileStatusField
          values={values}
          setValues={setValues}
          isEditing={isEditing}
          canSelectStatus={canSelectStatus}
          error={errors.status}
        />
      </FormLayout.Grid>
      <FormLayout.Item label="Descripción" error={errors.description}>
        <Textarea
          value={values.description}
          disabled={!isEditing}
          error={errors.description}
          rows={4}
          maxLength={1000}
          onChange={event => setValues(previous => ({ ...previous, description: event.target.value }))}
          placeholder="Responsabilidades y alcance funcional del Rol Agile."
        />
      </FormLayout.Item>
    </FormLayout>
  );
}
