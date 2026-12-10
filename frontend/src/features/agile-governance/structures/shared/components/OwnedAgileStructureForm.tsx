import type { Dispatch, SetStateAction } from 'react';
import { Textarea } from '@/components/ui/textarea';
import { AgileIdentityFields } from '@/features/agile-governance/shared/components/AgileIdentityFields';
import { AgilePersonPicker } from '@/features/agile-governance/shared/components/AgilePersonPicker';
import { AgileStatusField } from '@/features/agile-governance/shared/components/AgileStatusField';
import { FormLayout } from '@/shared/ui/FormLayout';
import type { OwnedAgileStructureFormValues } from '../domain/ownedAgileStructureForm.types';

export function OwnedAgileStructureForm<T extends OwnedAgileStructureFormValues>({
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
      <AgileIdentityFields
        values={values}
        setValues={setValues}
        isEditing={isEditing}
        errors={errors}
      />
      <FormLayout.Grid cols={2}>
        <FormLayout.Item label={ownerLabel} required error={errors.owner}>
          <AgilePersonPicker
            value={values.owner}
            onChange={owner => setValues(previous => ({ ...previous, owner }))}
            disabled={!isEditing}
            error={errors.owner}
            placeholder="Seleccionar responsable"
          />
        </FormLayout.Item>
        <AgileStatusField
          values={values}
          setValues={setValues}
          isEditing={isEditing}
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
          placeholder="Objetivo y alcance de esta estructura."
        />
      </FormLayout.Item>
    </FormLayout>
  );
}
