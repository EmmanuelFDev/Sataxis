import { useMemo, useRef, useState } from 'react';
import { t } from '@/utils/display';
import type { EnterpriseLookupItem } from '@/features/catalog/enterpriseLookupModel';
import type { ScopeDimensionValue } from '@/features/catalog/EnterpriseLookupPicker';
import type { EntityId } from '@/shared/entityId';
import { DisjointScopePicker, type DisjointScopePickerProps } from './DisjointScopePicker';
import { useEntityScopeOptions, type DimensionType } from './useEntityScopeOptions';

export interface EntityScopePickerProps
  extends Omit<DisjointScopePickerProps<EntityId>, 'options' | 'entityName'> {
  /** Tipo de entidad o dimensión a resolver (ej: 'Company', 'OrganizationUnit', 'Position', 'Person', etc.) */
  dimensionType: DimensionType;
  /** Dimensiones previas en la cadena jerárquica para filtrado encadenado */
  previousDimensions?: ScopeDimensionValue[];
  /** Nombre personalizado opcional para la entidad */
  entityName?: string;
  /** Callback opcional que devuelve los EnterpriseLookupItem completos seleccionados */
  onIncludedItemsChange?: (items: EnterpriseLookupItem[]) => void;
  /** Callback opcional que devuelve los EnterpriseLookupItem completos excluidos */
  onExcludedItemsChange?: (items: EnterpriseLookupItem[]) => void;
  /** Items previamente seleccionados para preservar metadatos si no están en la primera página */
  currentIncludedItems?: EnterpriseLookupItem[];
  currentExcludedItems?: EnterpriseLookupItem[];
}

/**
 * Componente Adaptador de Dominio para Selección de Alcance Disjunto:
 * Conecta el selector con el backend mediante `useEntityScopeOptions`,
 * opera directamente con `EntityId` garantizando tipado estricto sin genéricos innecesarios,
 * preserva los objetos seleccionados mediante un mapa unificado,
 * y propaga apertura, búsqueda remota, debounce y paginación a `DisjointScopePicker`.
 */
export function EntityScopePicker({
  dimensionType,
  previousDimensions,
  entityName: customEntityName,
  included,
  onIncludedChange,
  excluded = [],
  onExcludedChange,
  onIncludedItemsChange,
  onExcludedItemsChange,
  currentIncludedItems,
  currentExcludedItems,
  allowExclusions = true,
  hideInclusion = false,
  enableModalPicker = true,
  className,
  onOpenChange: externalOnOpenChange,
  ...restProps
}: EntityScopePickerProps) {
  const [isOpen, setIsOpen] = useState(false);

  const {
    options: rawOptions,
    items,
    entityName: resolvedEntityName,
    isLoading,
    isDebouncing,
    error,
    search,
    setSearch,
    total,
    hasNextPage,
    isFetchingNextPage,
    fetchNextPage,
  } = useEntityScopeOptions({
    dimensionType,
    previousDimensions,
    isOpen: isOpen && !restProps.disabled,
  });

  const finalEntityName = customEntityName || resolvedEntityName;

  // Mapa unificado de entidades: resultados de la página actual + incluidos actuales + excluidos actuales
  // Conserva también las selecciones provisionales del modal al buscar o refrescar.
  // Esta memoria resuelve etiquetas y DTOs; no agrega opciones de lecturas anteriores.
  const itemMemory = useRef(new Map<EntityId, EnterpriseLookupItem>());
  const itemMap = itemMemory.current;
  currentIncludedItems?.forEach(it => itemMap.set(it.id, it));
  currentExcludedItems?.forEach(it => itemMap.set(it.id, it));
  items.forEach(it => itemMap.set(it.id, it));

  // Lista de opciones para el selector: página actual + seleccionados para preservar etiquetas.
  // IMPORTANTE: cuando hay búsqueda activa NO inyectamos los seleccionados que no están
  // en la respuesta del backend; de lo contrario aparecerían aunque no coincidan con el término.
  const options = useMemo(() => {
    const opts = [...rawOptions];
    // Solo inyectar seleccionados fuera de la página actual cuando NO hay búsqueda.
    // Con búsqueda activa el backend ya filtra y los seleccionados deben obedecerla.
    if (search) return opts;

    const presentIds = new Set(opts.map((o) => o.value));

    const ensureOption = (item: EnterpriseLookupItem) => {
      if (!presentIds.has(item.id)) {
        opts.push({
          value: item.id,
          label: item.name,
          description: item.secondary,
          badge: t(item.status),
          group: item.kind,
        });
        presentIds.add(item.id);
      }
    };

    currentIncludedItems?.forEach(ensureOption);
    currentExcludedItems?.forEach(ensureOption);

    return opts;
  }, [rawOptions, currentIncludedItems, currentExcludedItems, search]);

  const handleIncludedChange = (vals: EntityId[]) => {
    onIncludedChange(vals);
    if (onIncludedItemsChange) {
      const selected = vals.map((val) => {
        const item = itemMap.get(val);
        if (!item) {
          throw new Error(
            `Violación interna: el ID seleccionado "${val}" no existe en el mapa de entidades.`
          );
        }
        return item;
      });
      onIncludedItemsChange(selected);
    }
  };

  const handleExcludedChange = (vals: EntityId[]) => {
    onExcludedChange?.(vals);
    if (onExcludedItemsChange) {
      const selected = vals.map((val) => {
        const item = itemMap.get(val);
        if (!item) {
          throw new Error(
            `Violación interna: el ID seleccionado "${val}" no existe en el mapa de entidades.`
          );
        }
        return item;
      });
      onExcludedItemsChange(selected);
    }
  };

  const handleOpenChange = (open: boolean) => {
    setIsOpen(open);
    externalOnOpenChange?.(open);
  };

  // Precedencia de errores: Error HTTP del catálogo prevalece sobre error de validación
  const effectiveError = error ? (error.message || 'Error al cargar opciones') : restProps.error;

  return (
    <DisjointScopePicker<EntityId>
      {...restProps}
      options={options}
      included={included}
      onIncludedChange={handleIncludedChange}
      excluded={excluded}
      onExcludedChange={handleExcludedChange}
      entityName={finalEntityName}
      allowExclusions={allowExclusions}
      hideInclusion={hideInclusion}
      enableModalPicker={enableModalPicker}
      isLoading={isLoading}
      isDebouncing={isDebouncing}
      search={search}
      onSearchChange={setSearch}
      remoteSearch={true}
      hasNextPage={hasNextPage}
      isFetchingNextPage={isFetchingNextPage}
      fetchNextPage={fetchNextPage}
      totalItems={total}
      error={effectiveError}
      className={className}
      onOpenChange={handleOpenChange}
    />
  );
}
