import { PersonSelect } from '@/features/persons';
import type { EntityId } from '@/shared/entityId';
import { organizationUnitEntityIdSchema } from '../../api/organizationUnitSchemas';
import { usePersonQuery } from '@/features/persons/form/hooks/usePersonQuery';
import { formatPersonFullName } from '@/features/persons/form/domain/personPresentation';

interface Props {
  value: EntityId | null;
  disabled?: boolean;
  error?: string;
  onChange: (value: EntityId | null) => void;
}

export function OrganizationUnitResponsibleSelect({ value, disabled, error, onChange }: Props) {
  const person = usePersonQuery(value);
  const selectedLabel = person.data ? `${formatPersonFullName(person.data)} · ${person.data.employeeNumber}` : undefined;

  return (
    <PersonSelect
      value={value ?? ''}
      disabled={disabled}
      selectedLabel={selectedLabel}
      placeholder="Sin responsable"
      error={error}
      onChange={(personId) => onChange(
        personId ? organizationUnitEntityIdSchema.parse(personId) : null,
      )}
    />
  );
}
