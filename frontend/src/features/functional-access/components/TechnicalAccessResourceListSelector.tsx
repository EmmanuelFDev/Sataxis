import { useMemo, useState } from 'react';
import { Database } from 'lucide-react';
import type { EntityId } from '@/shared/entityId';
import {
  ListSelector,
  type ListSelectorItem,
  PopoverModal,
  SelectorTriggerCard,
} from '@/shared/ui/ItemListSelector';
import type { TechnicalAccessResourceDefinition } from '../functionalAccessTypes';
import { useTechnicalAccessResourceOptionsQuery } from '../hooks/useTechnicalAccessResourceOptionsQuery';

export interface TechnicalAccessResourceListBodyProps {
  label?: string;
  items: ListSelectorItem[];
  selectedIds: string[];
  onSelectionChange: (ids: string[]) => void;
  isLoading?: boolean;
  error?: string | boolean | Error | null;
  disabled?: boolean;
  maxHeight?: string | number;
  minHeight?: string | number;
  searchPlaceholder?: string;
}

/**
 * Cuerpo reutilizable del selector de recursos técnicos existentes.
 * Se reutiliza tanto en modo inline como dentro del PopoverModal respetando la arquitectura.
 */
export function TechnicalAccessResourceListBody({
  label = 'Recurso existente',
  items,
  selectedIds,
  onSelectionChange,
  isLoading = false,
  error,
  disabled = false,
  maxHeight = 260,
  minHeight = 120,
  searchPlaceholder = 'Buscar recurso existente...',
}: TechnicalAccessResourceListBodyProps) {
  return (
    <ListSelector
      label={label}
      items={items}
      selectedIds={selectedIds}
      maxSelections={1}
      hideActions
      isLoading={isLoading}
      error={error}
      disabled={disabled}
      minHeight={minHeight}
      maxHeight={maxHeight}
      searchPlaceholder={searchPlaceholder}
      onSelectionChange={onSelectionChange}
    />
  );
}

export function toTechnicalAccessResourceSelectorItem(
  resource: TechnicalAccessResourceDefinition
): ListSelectorItem {
  return {
    id: String(resource.id ?? resource.externalReference),
    name: resource.externalReference,
    secondaryText: [
      resource.externalScope,
      resource.shared
        ? 'Compartido entre Aplicaciones'
        : 'Exclusivo de esta Aplicación',
    ]
      .filter(Boolean)
      .join(' · '),
  };
}

export interface TechnicalAccessResourceListSelectorProps {
  connectorId?: EntityId | null;
  businessApplicationId?: EntityId | null;
  action: string;
  selectedResource?: TechnicalAccessResourceDefinition | null;
  selectedResourceId?: EntityId | null;
  onSelectResource: (resource: TechnicalAccessResourceDefinition | null) => void;
  withModal?: boolean;
  disabled?: boolean;
  title?: string;
  maxHeight?: string | number;
  minHeight?: string | number;
  resources?: TechnicalAccessResourceDefinition[];
  isLoading?: boolean;
  error?: string | boolean | Error | null;
}

/**
 * Selector completo de Recursos Técnicos existentes, con soporte para modo inline
 * o modal mediante la prop `withModal`, siguiendo el patrón canónico de PersonListSelector.
 */
export function TechnicalAccessResourceListSelector({
  connectorId,
  businessApplicationId,
  action,
  selectedResource,
  selectedResourceId,
  onSelectResource,
  withModal = true,
  disabled = false,
  title = 'Recurso existente',
  maxHeight = 260,
  minHeight = 120,
  resources: externalResources,
  isLoading: externalIsLoading,
  error: externalError,
}: TechnicalAccessResourceListSelectorProps) {
  const [isModalOpen, setIsModalOpen] = useState(false);

  const internalQuery = useTechnicalAccessResourceOptionsQuery(
    connectorId,
    businessApplicationId,
    action,
    !externalResources && Boolean(connectorId && action)
  );

  const availableResources = externalResources ?? internalQuery.data ?? [];
  const isLoading = externalIsLoading ?? internalQuery.isLoading;
  const error = externalError ?? internalQuery.error;

  const selectorItems = useMemo(
    () => availableResources.map(toTechnicalAccessResourceSelectorItem),
    [availableResources]
  );

  const currentSelectedId = selectedResource?.id
    ? String(selectedResource.id)
    : selectedResourceId
      ? String(selectedResourceId)
      : '';

  const [modalDraftId, setModalDraftId] = useState<string[]>(
    currentSelectedId ? [currentSelectedId] : []
  );

  const resolvedSelectedItems = useMemo(() => {
    if (selectedResource?.id || selectedResource?.externalReference) {
      return [toTechnicalAccessResourceSelectorItem(selectedResource)];
    }
    const found = availableResources.find(
      (r) => String(r.id) === currentSelectedId
    );
    if (found) return [toTechnicalAccessResourceSelectorItem(found)];
    return [];
  }, [selectedResource, currentSelectedId, availableResources]);

  const handleOpenChange = (open: boolean) => {
    if (open) {
      setModalDraftId(currentSelectedId ? [currentSelectedId] : []);
    }
    setIsModalOpen(open);
  };

  const handleConfirm = () => {
    const selected = availableResources.find(
      (r) => String(r.id) === modalDraftId[0]
    );
    onSelectResource(selected ?? null);
    setIsModalOpen(false);
  };

  if (withModal) {
    const isSelected = resolvedSelectedItems.length > 0;
    const emptyText = 'Sin recurso seleccionado — haz clic para seleccionar';
    const actionLabel = isSelected ? 'Cambiar' : 'Seleccionar';

    return (
      <PopoverModal
        isOpen={isModalOpen}
        onOpenChange={handleOpenChange}
        onConfirm={handleConfirm}
        disabled={disabled}
        maxWidthClass="max-w-xl md:w-[580px]"
        trigger={
          <SelectorTriggerCard
            title={title}
            icon={<Database className="w-4 h-4" />}
            selectedItems={resolvedSelectedItems}
            emptyText={emptyText}
            actionLabel={actionLabel}
            disabled={disabled}
          />
        }
        title="Seleccionar Recurso Existente"
        subtitle="Seleccioná un recurso ya catalogado para reutilizar en este acceso"
        confirmLabel="Seleccionar"
        cancelLabel="Cancelar"
      >
        {isModalOpen && (
          <div className="flex flex-col gap-3">
            <TechnicalAccessResourceListBody
              label={title}
              items={selectorItems}
              selectedIds={modalDraftId}
              onSelectionChange={setModalDraftId}
              isLoading={isLoading}
              error={error}
              disabled={disabled}
              maxHeight={maxHeight}
              minHeight={minHeight}
            />
          </div>
        )}
      </PopoverModal>
    );
  }

  return (
    <TechnicalAccessResourceListBody
      label={title}
      items={selectorItems}
      selectedIds={currentSelectedId ? [currentSelectedId] : []}
      onSelectionChange={(ids) => {
        const selected = availableResources.find(
          (r) => String(r.id) === ids[0]
        );
        onSelectResource(selected ?? null);
      }}
      isLoading={isLoading}
      error={error}
      disabled={disabled}
      minHeight={minHeight}
      maxHeight={maxHeight}
    />
  );
}

export default TechnicalAccessResourceListSelector;
