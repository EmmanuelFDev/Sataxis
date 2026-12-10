import { useEffect, useMemo, useRef, useState } from 'react';
import { Plus, Trash2 } from 'lucide-react';
import { cn } from '@/lib/utils';
import { Pill } from '@/shared/ui/Pill/Pill';
import { MultiSelectCombobox, type MultiSelectOption } from '@/shared/ui/MultiSelectCombobox';

export interface DisjointScopePickerProps<T extends string | number = string | number> {
  /** Lista completa de opciones disponibles */
  options: MultiSelectOption<T>[];
  /** Valores incluidos (identificadores) */
  included: T[];
  /** Callback al cambiar los valores incluidos */
  onIncludedChange: (values: T[]) => void;
  /** Valores excluidos (identificadores) */
  excluded?: T[];
  /** Callback al cambiar los valores excluidos */
  onExcludedChange?: (values: T[]) => void;
  /** Etiqueta para el selector de inclusión */
  includeLabel?: string;
  /** Placeholder para el selector de inclusión */
  includePlaceholder?: string;
  /** Etiqueta para el selector de exclusión */
  excludeLabel?: string;
  /** Placeholder para el selector de exclusión */
  excludePlaceholder?: string;
  /** Si permite habilitar exclusiones */
  allowExclusions?: boolean;
  /** Ocultar el selector de inclusión y mostrar directamente el de exclusión (cuando se incluye todo por defecto) */
  hideInclusion?: boolean;
  /** Habilitar botón para abrir explorador en modal (por defecto true) */
  enableModalPicker?: boolean;
  /** Nombre de la entidad (ej: 'empresas', 'unidades', 'aplicaciones') */
  entityName?: string;
  /** Estado de carga asíncrona desde backend */
  isLoading?: boolean;
  /** Si debe agrupar los elementos por categoría en el modal explorador (por defecto false) */
  groupByCategory?: boolean;
  /** Estado de error o feedback visual */
  error?: boolean | string;
  /** Clases CSS adicionales */
  className?: string;
  /** Término de búsqueda controlado */
  search?: string;
  /** Callback al cambiar el término de búsqueda */
  onSearchChange?: (search: string) => void;
  /** Si la búsqueda es remota (servidor) */
  remoteSearch?: boolean;
  /** Continuación remota bajo demanda, tanto en el combo como en el modal. */
  hasNextPage?: boolean;
  isFetchingNextPage?: boolean;
  fetchNextPage?: () => void | Promise<unknown>;
  /** Total de elementos reportados por el backend */
  totalItems?: number;
  /** Si está en espera de debounce */
  isDebouncing?: boolean;
  /** Deshabilitar el componente */
  disabled?: boolean;
  /** Callback al abrir o cerrar cualquiera de los selectores o modales */
  onOpenChange?: (open: boolean) => void;
}

/**
 * Componente DisjointScopePicker:
 * Garantiza de forma estricta y matemática que los conjuntos de Inclusión y Exclusión
 * sean mutuamente excluyentes (disjuntos: Incluidos ∩ Excluidos = ∅).
 *
 * Utiliza MultiSelectCombobox con soporte nativo de modal picker unificado al costado del input.
 */
export function DisjointScopePicker<T extends string | number = string | number>({
  options = [],
  included = [],
  onIncludedChange,
  excluded = [],
  onExcludedChange,
  includeLabel,
  includePlaceholder,
  excludeLabel,
  excludePlaceholder,
  allowExclusions = true,
  hideInclusion = false,
  enableModalPicker = true,
  entityName = 'elementos',
  isLoading = false,
  groupByCategory = false,
  error,
  className,
  search,
  onSearchChange,
  remoteSearch,
  hasNextPage,
  isFetchingNextPage,
  fetchNextPage,
  totalItems,
  isDebouncing,
  disabled = false,
  onOpenChange,
}: DisjointScopePickerProps<T>) {
  const [showExclusions, setShowExclusions] = useState(excluded.length > 0);
  const [isIncludeOpen, setIsIncludeOpen] = useState(false);
  const [isExcludeOpen, setIsExcludeOpen] = useState(false);

  const isAnyOpen = isIncludeOpen || isExcludeOpen;
  const prevIsAnyOpenRef = useRef(isAnyOpen);

  useEffect(() => {
    if (prevIsAnyOpenRef.current !== isAnyOpen) {
      prevIsAnyOpenRef.current = isAnyOpen;
      onOpenChange?.(isAnyOpen);
    }
  }, [isAnyOpen, onOpenChange]);

  // Conjunto A: Opciones disponibles para "Incluir"
  const includedAvailableOptions = useMemo(() => {
    const excludedSet = new Set(excluded);
    return options.filter((opt) => !excludedSet.has(opt.value));
  }, [options, excluded]);

  // Conjunto B: Opciones disponibles para "Excluir"
  const excludedAvailableOptions = useMemo(() => {
    const includedSet = new Set(included);
    return options.filter((opt) => !includedSet.has(opt.value));
  }, [options, included]);

  const handleIncludedChange = (newIncluded: T[]) => {
    onIncludedChange(newIncluded);
    if (excluded.length > 0 && onExcludedChange) {
      const newIncludedSet = new Set(newIncluded);
      const filteredExcluded = excluded.filter((id) => !newIncludedSet.has(id));
      if (filteredExcluded.length !== excluded.length) {
        onExcludedChange(filteredExcluded);
      }
    }
  };

  const handleExcludedChange = (newExcluded: T[]) => {
    onExcludedChange?.(newExcluded);
    if (included.length > 0) {
      const newExcludedSet = new Set(newExcluded);
      const filteredIncluded = included.filter((id) => !newExcludedSet.has(id));
      if (filteredIncluded.length !== included.length) {
        onIncludedChange(filteredIncluded);
      }
    }
  };

  const handleToggleExclusions = () => {
    if (showExclusions && excluded.length > 0) {
      onExcludedChange?.([]);
    }
    setShowExclusions(!showExclusions);
  };

  // Modo "Todo Incluido": Se oculta la inclusión y se expone directamente la exclusión
  if (hideInclusion) {
    return (
      <div className={cn('flex flex-col gap-1.5 w-full', className)}>
        <div className="flex items-center justify-between">
          <label className="text-xs font-semibold text-primary-color flex items-center gap-1.5">
            <span>{excludeLabel || `Excluir ${entityName}`}</span>
            {excluded.length > 0 ? (
              <Pill size="xs" variant="default">
                {excluded.length} {excluded.length === 1 ? 'excluido' : 'excluidos'}
              </Pill>
            ) : (
              <span className="text-[11px] font-normal text-secondary-color italic">
                (Opcional - sin exclusiones)
              </span>
            )}
          </label>
        </div>

        <MultiSelectCombobox
          options={options}
          value={excluded}
          onChange={handleExcludedChange}
          placeholder={excludePlaceholder || `Seleccionar ${entityName} a excluir (opcional)...`}
          searchPlaceholder={`Buscar ${entityName}...`}
          enableModalPicker={enableModalPicker}
          entityName={entityName}
          modalTitle={`Seleccionar ${entityName} a excluir`}
          modalDescription="Las entidades seleccionadas serán excluidas de la evaluación"
          disabled={disabled}
          isLoading={isLoading}
          error={error}
          search={search}
          onSearchChange={onSearchChange}
          remoteSearch={remoteSearch}
          hasNextPage={hasNextPage}
          isFetchingNextPage={isFetchingNextPage}
          fetchNextPage={fetchNextPage}
          totalItems={totalItems}
          isDebouncing={isDebouncing}
          onOpenChange={setIsExcludeOpen}
        />
        {Boolean(error) && (
          <span className="text-[11px] text-red-500 font-medium">
            {typeof error === 'string' ? error : `Error en la configuración de ${entityName}.`}
          </span>
        )}
      </div>
    );
  }

  return (
    <div className={cn('flex flex-col gap-3 w-full', className)}>
      {/* ── 1. SELECTOR PRINCIPAL: INCLUIR ── */}
      <div className="flex flex-col gap-1.5 w-full">
        <div className="flex items-center justify-between">
          <label className="text-xs font-semibold text-primary-color flex items-center gap-1.5">
            <span>{includeLabel || `Incluir ${entityName}`}</span>
            {included.length > 0 && (
              <Pill size="xs" variant="default">
                {included.length} {included.length === 1 ? 'seleccionado' : 'seleccionados'}
              </Pill>
            )}
          </label>

          {allowExclusions && !showExclusions && (
            <button
              type="button"
              onClick={() => setShowExclusions(true)}
              className="flex items-center gap-1 px-2 py-0.5 text-[11px] font-semibold text-secondary-color hover:text-primary-color hover:bg-[var(--background-muted)] rounded-md border border-soft transition-colors cursor-pointer"
            >
              <Plus className="size-3" />
              <span>Excluir {entityName}</span>
            </button>
          )}
        </div>

        <MultiSelectCombobox
          options={includedAvailableOptions}
          value={included}
          onChange={handleIncludedChange}
          placeholder={includePlaceholder || `Seleccionar ${entityName} a incluir...`}
          searchPlaceholder={`Buscar ${entityName}...`}
          enableModalPicker={enableModalPicker}
          entityName={entityName}
          modalTitle={`Seleccionar ${entityName} a incluir`}
          modalDescription="Explora el catálogo completo con filtros y selección múltiple"
          disabled={disabled}
          isLoading={isLoading}
          groupByCategory={groupByCategory}
          error={error}
          search={search}
          onSearchChange={onSearchChange}
          remoteSearch={remoteSearch}
          hasNextPage={hasNextPage}
          isFetchingNextPage={isFetchingNextPage}
          fetchNextPage={fetchNextPage}
          totalItems={totalItems}
          isDebouncing={isDebouncing}
          onOpenChange={setIsIncludeOpen}
        />
        {Boolean(error) && included.length === 0 && (
          <span className="text-[11px] text-red-500 font-medium">
            {typeof error === 'string' ? error : `Debes seleccionar al menos un elemento para incluir.`}
          </span>
        )}
      </div>

      {/* ── 2. SELECTOR SECUNDARIO: EXCLUIR ── */}
      {allowExclusions && showExclusions && (
        <div className="flex flex-col gap-1.5 w-full pt-1 animate-in fade-in-0 duration-100">
          <div className="flex items-center justify-between">
            <label className="text-xs font-semibold text-primary-color flex items-center gap-1.5">
              <span>{excludeLabel || `Excluir ${entityName}`}</span>
              {excluded.length > 0 && (
                <Pill size="xs" variant="default">
                  {excluded.length} {excluded.length === 1 ? 'excluido' : 'excluidos'}
                </Pill>
              )}
            </label>

            <button
              type="button"
              onClick={handleToggleExclusions}
              className="flex items-center gap-1 px-2 py-0.5 text-[11px] font-semibold text-rose-600  hover:bg-rose-50 dark:hover:bg-rose-950/30 rounded-md border border-rose-200 dark:border-rose-900/50 transition-colors cursor-pointer"
            >
              <Trash2 className="size-3" />
              <span>Quitar exclusión</span>
            </button>
          </div>

          <MultiSelectCombobox
            options={excludedAvailableOptions}
            value={excluded}
            onChange={handleExcludedChange}
            placeholder={excludePlaceholder || `Seleccionar ${entityName} a excluir...`}
            searchPlaceholder={`Buscar ${entityName}...`}
            enableModalPicker={enableModalPicker}
            entityName={entityName}
            modalTitle={`Seleccionar ${entityName} a excluir`}
            modalDescription="Las entidades excluidas no participarán en la evaluación"
            disabled={disabled}
            isLoading={isLoading}
            groupByCategory={groupByCategory}
            search={search}
            onSearchChange={onSearchChange}
            remoteSearch={remoteSearch}
            hasNextPage={hasNextPage}
            isFetchingNextPage={isFetchingNextPage}
            fetchNextPage={fetchNextPage}
            totalItems={totalItems}
            isDebouncing={isDebouncing}
            onOpenChange={setIsExcludeOpen}
          />
        </div>
      )}
    </div>
  );
}
