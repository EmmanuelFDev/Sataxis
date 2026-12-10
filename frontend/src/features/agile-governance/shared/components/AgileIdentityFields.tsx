import { useId, type Dispatch, type SetStateAction } from 'react';
import { Input } from '@/components/ui/input';
import { FormLayout } from '@/shared/ui/FormLayout';

export interface AgileIdentityValues {
  code: string;
  name: string;
}

export function AgileIdentityFields<T extends AgileIdentityValues>({
  values,
  setValues,
  isEditing,
  canEditCode = isEditing,
  nameMaxLength = 180,
  errors,
}: {
  values: T;
  setValues: Dispatch<SetStateAction<T>>;
  isEditing: boolean;
  canEditCode?: boolean;
  nameMaxLength?: number;
  errors: Record<string, string>;
}) {
  const fieldId = useId();

  return (
    <FormLayout.Grid cols={2}>
      <FormLayout.Item
        label="Código"
        htmlFor={`${fieldId}-code`}
        required
        error={errors.code}
      >
        <Input
          id={`${fieldId}-code`}
          value={values.code}
          disabled={!canEditCode}
          maxLength={64}
          error={errors.code}
          placeholder="Código único"
          onChange={event => setValues(previous => ({ ...previous, code: event.target.value }))}
        />
      </FormLayout.Item>
      <FormLayout.Item
        label="Nombre"
        htmlFor={`${fieldId}-name`}
        required
        error={errors.name}
      >
        <Input
          id={`${fieldId}-name`}
          value={values.name}
          disabled={!isEditing}
          maxLength={nameMaxLength}
          error={errors.name}
          placeholder="Nombre visible"
          onChange={event => setValues(previous => ({ ...previous, name: event.target.value }))}
        />
      </FormLayout.Item>
    </FormLayout.Grid>
  );
}
