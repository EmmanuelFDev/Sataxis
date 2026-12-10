import type { Dispatch, SetStateAction } from 'react';
import { Textarea } from '@/components/ui/textarea';
import { AgileIdentityFields } from '@/features/agile-governance/shared/components/AgileIdentityFields';
import { AgileOrganizationUnitPicker } from '@/features/agile-governance/shared/components/AgileOrganizationUnitPicker';
import { AgileStatusField } from '@/features/agile-governance/shared/components/AgileStatusField';
import { FormLayout } from '@/shared/ui/FormLayout';
import type { TribeFormValues } from '../../domain/tribe.types';

export function TribeGeneralTab({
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
      <AgileIdentityFields
        values={values}
        setValues={setValues}
        isEditing={isEditing}
        nameMaxLength={160}
        errors={errors}
      />
      <FormLayout.Grid cols={2}>
        <AgileStatusField
          values={values}
          setValues={setValues}
          isEditing={isEditing}
          error={errors.status}
        />
        <FormLayout.Item label="Unidad patrocinadora" error={errors.sponsorOrganizationUnit}>
          <AgileOrganizationUnitPicker
            value={values.sponsorOrganizationUnit}
            onChange={sponsorOrganizationUnit => setValues(previous => ({
              ...previous,
              sponsorOrganizationUnit,
            }))}
            disabled={!isEditing}
            error={errors.sponsorOrganizationUnit}
            placeholder="Seleccionar unidad patrocinadora"
          />
        </FormLayout.Item>
      </FormLayout.Grid>
      <FormLayout.Item label="Descripción" error={errors.description}>
        <Textarea
          value={values.description}
          disabled={!isEditing}
          error={errors.description}
          rows={3}
          maxLength={1000}
          onChange={event => setValues(previous => ({ ...previous, description: event.target.value }))}
          placeholder="Misión, dominio o flujo de valor que reúne esta Tribe."
        />
      </FormLayout.Item>
    </FormLayout>
  );
}
