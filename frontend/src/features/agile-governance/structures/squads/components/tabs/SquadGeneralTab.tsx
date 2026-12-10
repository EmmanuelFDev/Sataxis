import type { Dispatch, SetStateAction } from 'react';
import { Textarea } from '@/components/ui/textarea';
import { AgileIdentityFields } from '@/features/agile-governance/shared/components/AgileIdentityFields';
import { AgileStatusField } from '@/features/agile-governance/shared/components/AgileStatusField';
import { TribePicker } from '@/features/agile-governance/structures/tribes/components/TribePicker';
import { FormLayout } from '@/shared/ui/FormLayout';
import type { SquadFormValues } from '../../domain/squad.types';

export function SquadGeneralTab({
  values,
  setValues,
  isEditing,
  errors,
}: {
  values: SquadFormValues;
  setValues: Dispatch<SetStateAction<SquadFormValues>>;
  isEditing: boolean;
  errors: Record<string, string>;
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
        <FormLayout.Item label="Tribe" required error={errors.tribe}>
          <TribePicker
            value={values.tribe}
            onChange={tribe => setValues(previous => ({ ...previous, tribe }))}
            disabled={!isEditing}
            error={errors.tribe}
          />
        </FormLayout.Item>
        <AgileStatusField
          values={values}
          setValues={setValues}
          isEditing={isEditing}
          error={errors.status}
        />
      </FormLayout.Grid>
      <FormLayout.Item label="Objetivo" error={errors.objective}>
        <Textarea
          value={values.objective}
          disabled={!isEditing}
          error={errors.objective}
          rows={4}
          maxLength={1200}
          onChange={event => setValues(previous => ({ ...previous, objective: event.target.value }))}
          placeholder="Resultado o misión operativa a cargo del Squad."
        />
      </FormLayout.Item>
    </FormLayout>
  );
}
