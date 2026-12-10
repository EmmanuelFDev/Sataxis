import { PersonSelect } from '@/features/persons/selectors/PersonSelect';
import { responsiblePersonLabel } from '@/features/responsibles/domain/responsiblePresentation';
import type { AgileEntityReference } from '../domain/agileCommon.types';

export interface AgilePersonPickerProps {
  value: AgileEntityReference | null;
  onChange: (value: AgileEntityReference | null) => void;
  disabled?: boolean;
  error?: string;
  placeholder?: string;
}

export function AgilePersonPicker({
  value,
  onChange,
  disabled = false,
  error,
  placeholder = 'Seleccionar identidad',
}: AgilePersonPickerProps) {
  return (
    <PersonSelect
      value={value?.id ?? ''}
      selectedLabel={value?.name}
      onChange={(personId, person) => {
        if (!personId) {
          onChange(null);
          return;
        }
        if (!person) return;
        onChange({
          id: personId,
          code: person.employeeNumber ?? '',
          name: responsiblePersonLabel(person),
        });
      }}
      disabled={disabled}
      error={error}
      placeholder={placeholder}
    />
  );
}
