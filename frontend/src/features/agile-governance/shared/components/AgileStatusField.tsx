import type { Dispatch, SetStateAction } from 'react';
import { CustomSelect } from '@/components/ui/selects/CustomSelect';
import { FormLayout } from '@/shared/ui/FormLayout';
import type { AgileStatus } from '../domain/agileCommon.types';

export interface AgileStatusValues {
  status: AgileStatus;
}

export function AgileStatusField<T extends AgileStatusValues>({
  values,
  setValues,
  isEditing,
  error,
  className,
  canSelectStatus,
}: {
  values: T;
  setValues: Dispatch<SetStateAction<T>>;
  isEditing: boolean;
  error?: string;
  className?: string;
  canSelectStatus?: (status: AgileStatus) => boolean;
}) {
  const statuses: AgileStatus[] = ['Activo', 'Inactivo'];
  const options = statuses.filter(status => status === values.status || !canSelectStatus || canSelectStatus(status));
  return (
    <FormLayout.Item label="Estado" error={error} className={className}>
      <CustomSelect
        name="status"
        value={values.status}
        disabled={!isEditing || options.length < 2}
        error={error}
        size="full"
        options={options.map(value => ({ value, label: value }))}
        onChange={event => setValues(previous => ({
          ...previous,
          status: event.target.value as AgileStatus,
        }))}
      />
    </FormLayout.Item>
  );
}
