import { useMemo } from 'react';
import type { EntityId } from '@/shared/entityId';
import { FormItem } from '@/shared/ui/FormLayout/FormLayout';
import { MultiSelectCombobox, type MultiSelectOption } from '@/shared/ui/MultiSelectCombobox';
import type { TechnicalAccessResourceDefinition, TechnicalAccessResourceOption } from '../functionalAccessTypes';
import { useTechnicalAccessResourceOptionsQuery } from '../hooks/useTechnicalAccessResourceOptionsQuery';

export interface TechnicalAccessResourceSelectProps {
  connectorId?: EntityId | null;
  businessApplicationId?: EntityId | null;
  action: string;
  value?: EntityId | null;
  selectedOption?: TechnicalAccessResourceDefinition | null;
  onChange: (id: EntityId | '', resource?: TechnicalAccessResourceOption) => void;
  disabled?: boolean;
  error?: string;
}

function resourceOption(resource: TechnicalAccessResourceDefinition, id: EntityId): MultiSelectOption<EntityId> {
  return {
    value: id,
    label: resource.externalScope ? `${resource.externalReference} (${resource.externalScope})` : resource.externalReference,
    description: resource.shared ? 'Compartido entre Aplicaciones' : 'Exclusivo de esta Aplicación',
  };
}

export function TechnicalAccessResourceSelect({
  connectorId, businessApplicationId, action, value, selectedOption, onChange, disabled = false, error,
}: TechnicalAccessResourceSelectProps) {
  const resources = useTechnicalAccessResourceOptionsQuery(connectorId, businessApplicationId, action, !disabled);
  const options = useMemo(() => (resources.data ?? []).map(resource => resourceOption(resource, resource.id)), [resources.data]);
  const selected = resources.data?.find(resource => resource.id === value)
    ?? (selectedOption?.id === value ? selectedOption : null);
  const selectedOptions = value && selected ? [resourceOption(selected, value)] : [];
  const message = error ?? resources.error?.message;

  return (
    <FormItem label="Recurso existente" required error={message}>
      <MultiSelectCombobox<EntityId>
        title="Recurso existente"
        value={value ? [value] : []}
        selectedOptions={selectedOptions}
        options={options}
        onChange={ids => {
          const id = ids[0];
          if (!id) {
            onChange('');
            return;
          }
          const resource = resources.data?.find(candidate => candidate.id === id);
          if (resource) onChange(id, resource);
        }}
        placeholder="Seleccionar recurso existente"
        searchPlaceholder="Buscar recurso existente..."
        disabled={disabled || !connectorId || !action}
        isLoading={resources.isLoading}
        error={message}
        maxSelections={1}
        showSelectAll={false}
        onOpenChange={open => { if (open && !disabled && connectorId && action) void resources.refetch({ cancelRefetch: false }); }}
      />
    </FormItem>
  );
}
