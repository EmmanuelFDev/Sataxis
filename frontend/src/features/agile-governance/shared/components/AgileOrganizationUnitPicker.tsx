import { OrganizationUnitSelect } from '@/features/organization-units/components/selectors/OrganizationUnitSelect';
import type { AgileEntityReference } from '../domain/agileCommon.types';

export interface AgileOrganizationUnitPickerProps {
  value: AgileEntityReference | null;
  onChange: (value: AgileEntityReference | null) => void;
  disabled?: boolean;
  error?: string;
  placeholder?: string;
}

export function AgileOrganizationUnitPicker({
  value,
  onChange,
  disabled = false,
  error,
  placeholder = 'Seleccionar unidad organizativa',
}: AgileOrganizationUnitPickerProps) {
  return (
    <OrganizationUnitSelect
      value={value?.id}
      selectedOption={value ? { id: value.id, code: value.code, name: value.name } : null}
      onChange={(organizationUnitId, option) => {
        if (!organizationUnitId) {
          onChange(null);
          return;
        }
        if (!option) return;
        onChange({
          id: organizationUnitId,
          code: option.code ?? '',
          name: option.name,
        });
      }}
      disabled={disabled}
      error={error}
      placeholder={placeholder}
    />
  );
}
