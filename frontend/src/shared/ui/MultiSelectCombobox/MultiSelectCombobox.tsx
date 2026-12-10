import React, { useMemo, useRef, useState, useEffect, useId } from 'react';
import { Check, ChevronDown, Loader2, Maximize2, X } from 'lucide-react';
import { cn } from '@/lib/utils';
import { Pill } from '@/shared/ui/Pill/Pill';
import { filterPillClassName, filterPillRemoveButtonClassName } from '@/shared/ui/FilterBar/filterPillStyles';
import { Popover, PopoverContent, PopoverTrigger } from '@/components/ui/popover';
import { TooltipIconButton } from '@/components/TooltipIconButton';
import { ListSelectorModal } from '@/shared/ui/ItemListSelector/ListSelectorModal';
import { type ListSelectorItem } from '@/shared/ui/ItemListSelector/ListSelector';
import { ComboboxSearchField } from './ComboboxSearchField';
import { FittedSelectionTags, HiddenSelectionCount } from './FittedSelectionTags';
import { useSelectorInfiniteScroll } from '@/shared/hooks/useSelectorInfiniteScroll';
import {
  EmptyEntityCreateLink,
  type EmptyEntityCreateAction,
} from '@/shared/navigation/EmptyEntityCreateLink';
import type { EntityListNavigationKind } from '@/shared/navigation/entityListNavigation';
import { Checkbox } from '@/components/ui/checkbox';
import { normalizeSearchText } from '@/shared/utils/textSearch';

const COMBOBOX_OPEN_EVENT = 'sataxis:combobox-open';

export interface MultiSelectOption<T = string | number> {
  value: T;
  label: string;
  description?: string;
  badge?: string;
  disabled?: boolean;
  group?: string;
  icon?: React.ReactNode;
  tone?: 'default' | 'danger' | 'success' | 'warning';
}

export interface MultiSelectComboboxProps<T = string | number> {
  /** Lista de opciones disponibles */
  options: MultiSelectOption<T>[];
  /** Opciones seleccionadas persistentes para preservar sus etiquetas en búsquedas remotas o paginación */
  selectedOptions?: MultiSelectOption<T>[];
  /** Valores actualmente seleccionados */
  value?: T[];
  /** Callback al cambiar la selección */
  onChange?: (selectedValues: T[]) => void;
  /** Texto placeholder cuando no hay selección */
  placeholder?: string;
  /** Placeholder del buscador interno */
  searchPlaceholder?: string;
  /** Muestra la búsqueda dentro del desplegable. */
  searchable?: boolean;
  /** Permite limpiar la selección desde el trigger. */
  clearable?: boolean;
  /** Máximo de tags visibles. «auto» muestra los nombres completos que entren en el ancho del selector. */
  maxVisibleTags?: number | 'auto';
  /** Habilitar botón de seleccionar todos / deseleccionar todos */
  showSelectAll?: boolean;
  /** Permite alternar el listado entre todas las opciones y sólo las seleccionadas. */
  showSelectedOnly?: boolean;
  /** Deshabilitar el componente */
  disabled?: boolean;
  /** Mensaje o estado de error */
  error?: string | boolean | Error | null;
  /** Clases CSS adicionales para el contenedor */
  className?: string;
  /** Variante visual del trigger. tableFilter replica el control compacto usado en filtros de grilla. */
  triggerVariant?: 'default' | 'tableFilter';
  /** Icono opcional ubicado al inicio del trigger. */
  triggerIcon?: React.ReactNode;
  /** Etiqueta fija opcional antes del valor seleccionado, usada por filtros de tabla. */
  triggerLabel?: React.ReactNode;
  /** Título accesible */
  title?: string;
  /** 
   * Máximo de selecciones permitidas 
   * Si se especifica 1, actúa como un select-one que cierra el combobox al elegir 
   */
  maxSelections?: number;
  /** Habilitar botón integrado para abrir modal explorador con catálogo completo */
  enableModalPicker?: boolean;
  /** Título del modal cuando se expande */
  modalTitle?: string;
  /** Subtítulo o descripción del modal */
  modalDescription?: string;
  /** Nombre de la entidad (ej: 'personas', 'roles') para tooltips y modales */
  entityName?: string;
  /** Callback externo opcional al clickear el botón de explorar */
  onExploreClick?: () => void;
  /** Si está cargando datos asíncronos */
  isLoading?: boolean;
  /** Si debe agrupar los elementos por categoría en el modal explorador (por defecto false) */
  groupByCategory?: boolean;
  /** Término de búsqueda controlado */
  search?: string;
  /** Callback al cambiar el término de búsqueda */
  onSearchChange?: (search: string) => void;
  /** Si la búsqueda es remota (servidor). Si es true, no filtra localmente options */
  remoteSearch?: boolean;
  /** Total de elementos reportados por el backend */
  totalItems?: number;
  /** Si está en espera de debounce tras escribir en la búsqueda */
  isDebouncing?: boolean;
  /** Los resultados remotos se amplían exclusivamente mediante scroll infinito. */
  pagingMode?: 'infinite';
  /** Si hay siguiente página para scroll infinito */
  hasNextPage?: boolean;
  /** Si está cargando la siguiente página en scroll infinito */
  isFetchingNextPage?: boolean;
  /** Callback para cargar la siguiente página en scroll infinito */
  fetchNextPage?: () => void | Promise<any>;
  /** Callback al abrir o cerrar el combobox o el modal */
  onOpenChange?: (open: boolean) => void;
  /** Enlace opcional para abrir el alta de la entidad en una nueva pestaña cuando el catálogo está vacío. */
  emptyCreateAction?: EmptyEntityCreateAction | EntityListNavigationKind;
}

/**
 * Selector múltiple empresarial con tags interactivos, búsqueda en tiempo real y micro-animaciones.
 */
export function MultiSelectCombobox<T extends string | number = string | number>({
  options = [],
  selectedOptions = [],
  value = [],
  onChange,
  placeholder = 'Seleccionar opciones...',
  searchPlaceholder = 'Buscar opción...',
  searchable = true,
  clearable = true,
  maxVisibleTags = 2,
  showSelectAll = true,
  showSelectedOnly = false,
  maxSelections,
  disabled = false,
  error,
  className,
  triggerVariant = 'default',
  triggerIcon,
  triggerLabel,
  title,
  enableModalPicker = false,
  modalTitle,
  modalDescription,
  entityName,
  onExploreClick,
  isLoading = false,
  groupByCategory = false,
  search: controlledSearch,
  onSearchChange,
  remoteSearch = false,
  totalItems,
  isDebouncing = false,
  pagingMode = 'infinite',
  hasNextPage = false,
  isFetchingNextPage = false,
  fetchNextPage,
  onOpenChange,
  emptyCreateAction,
}: MultiSelectComboboxProps<T>) {
  const instanceId = useId();
  const [open, setOpen] = useState(false);
  const [isModalOpen, setIsModalOpen] = useState(false);
  const [internalSearch, setInternalSearch] = useState('');
  const [inputValue, setInputValue] = useState('');
  const [isDebouncingInternal, setIsDebouncingInternal] = useState(false);
  const debounceTimerRef = useRef<ReturnType<typeof setTimeout> | null>(null);
  const searchInputRef = useRef<HTMLInputElement>(null);
  const triggerRef = useRef<HTMLDivElement>(null);
  const popoverContentRef = useRef<HTMLDivElement>(null);
  const listContainerRef = useRef<HTMLDivElement>(null);
  const { onKeyDown: handleInfiniteKeyDown, ...infiniteScroll } = useSelectorInfiniteScroll({
    hasNextPage: pagingMode === 'infinite' && hasNextPage,
    isFetchingNextPage, isLoading, fetchNextPage, threshold: 24, scrollRef: listContainerRef,
  });
  const itemRefs = useRef<(HTMLDivElement | null)[]>([]);
  const [activeIndex, setActiveIndex] = useState<number>(-1);

  const isAnyOpen = open || isModalOpen;
  const prevIsAnyOpenRef = useRef(isAnyOpen);

  useEffect(() => {
    const closeWhenAnotherComboboxOpens = (event: Event) => {
      if ((event as CustomEvent<string>).detail !== instanceId) setOpen(false);
    };
    window.addEventListener(COMBOBOX_OPEN_EVENT, closeWhenAnotherComboboxOpens);
    return () => window.removeEventListener(COMBOBOX_OPEN_EVENT, closeWhenAnotherComboboxOpens);
  }, [instanceId]);

  useEffect(() => {
    if (!open) return;
    const closeOnOutsidePointerDown = (event: PointerEvent) => {
      const target = event.target as Node | null;
      if (!target
        || triggerRef.current?.contains(target)
        || popoverContentRef.current?.contains(target)) return;
      setOpen(false);
    };
    document.addEventListener('pointerdown', closeOnOutsidePointerDown, true);
    return () => document.removeEventListener('pointerdown', closeOnOutsidePointerDown, true);
  }, [open]);

  useEffect(() => {
    if (prevIsAnyOpenRef.current !== isAnyOpen) {
      prevIsAnyOpenRef.current = isAnyOpen;
      onOpenChange?.(isAnyOpen);
    }
  }, [isAnyOpen, onOpenChange]);

  const isControlledSearch = controlledSearch !== undefined;
  const currentSearch = isControlledSearch ? controlledSearch : internalSearch;

  // Sincronizar el input con currentSearch cuando cambia externamente
  useEffect(() => {
    setInputValue(currentSearch);
  }, [currentSearch]);

  // Limpiar timer de debounce al desmontar
  useEffect(() => {
    return () => {
      if (debounceTimerRef.current) {
        clearTimeout(debounceTimerRef.current);
      }
    };
  }, []);

  const handleSearchChange = (val: string) => {
    setInputValue(val);

    if (debounceTimerRef.current) {
      clearTimeout(debounceTimerRef.current);
      debounceTimerRef.current = null;
    }

    // Si el usuario borra completamente la búsqueda, emitir de inmediato sin retraso
    if (val === '') {
      setIsDebouncingInternal(false);
      if (!isControlledSearch) {
        setInternalSearch('');
      }
      onSearchChange?.('');
      return;
    }

    if (!isControlledSearch && !remoteSearch) {
      setInternalSearch(val);
    }

    // Debounce de 300ms tras cada keystroke
    setIsDebouncingInternal(true);
    debounceTimerRef.current = setTimeout(() => {
      setIsDebouncingInternal(false);
      if (!isControlledSearch && remoteSearch) {
        setInternalSearch(val);
      }
      onSearchChange?.(val);
    }, 300);
  };

  // Cache persistente de opciones conocidas para preservar etiquetas en búsquedas remotas y paginación
  const [cachedOptionMap, setCachedOptionMap] = useState<Map<T, MultiSelectOption<T>>>(() => {
    const map = new Map<T, MultiSelectOption<T>>();
    options.forEach((opt) => map.set(opt.value, opt));
    selectedOptions.forEach((opt) => map.set(opt.value, opt));
    return map;
  });

  useEffect(() => {
    setCachedOptionMap((prev) => {
      let changed = false;
      const next = new Map(prev);
      options.forEach((opt) => {
        const existing = next.get(opt.value);
        if (!existing || existing.label !== opt.label || existing.description !== opt.description
          || existing.group !== opt.group
          || existing.badge !== opt.badge || existing.tone !== opt.tone) {
          next.set(opt.value, opt);
          changed = true;
        }
      });
      selectedOptions.forEach((opt) => {
        const existing = next.get(opt.value);
        if (!existing || existing.label !== opt.label || existing.description !== opt.description
          || existing.group !== opt.group
          || existing.badge !== opt.badge || existing.tone !== opt.tone) {
          next.set(opt.value, opt);
          changed = true;
        }
      });
      return changed ? next : prev;
    });
  }, [options, selectedOptions]);

  // Mapeo rápido de opciones
  const optionMap = useMemo(() => {
    const map = new Map<T, MultiSelectOption<T>>();
    options.forEach((opt) => map.set(opt.value, opt));
    selectedOptions.forEach((opt) => map.set(opt.value, opt));
    return map;
  }, [options, selectedOptions]);

  const selectedSet = useMemo(() => new Set(value), [value]);
  const [selectedOnly, setSelectedOnly] = useState(false);

  useEffect(() => {
    if (value.length === 0) setSelectedOnly(false);
  }, [value.length]);

  // En modo remoto el backend filtra el catálogo general. La vista de seleccionadas se arma
  // desde la selección persistente para no perder elementos fuera de la página cargada.
  const displayedOptions = useMemo(() => {
    const candidates = selectedOnly
      ? value.flatMap(selectedValue => {
        const option = optionMap.get(selectedValue) ?? cachedOptionMap.get(selectedValue);
        return option ? [option] : [];
      })
      : options;
    if (remoteSearch && !selectedOnly) return candidates;

    const q = normalizeSearchText(currentSearch);
    if (!q) return candidates;

    return candidates.filter(
      (opt) =>
        normalizeSearchText(opt.label).includes(q) ||
        (opt.description && normalizeSearchText(opt.description).includes(q)) ||
        (opt.group && normalizeSearchText(opt.group).includes(q))
    );
  }, [cachedOptionMap, currentSearch, optionMap, options, remoteSearch, selectedOnly, value]);

  const toggleOption = (val: T, closeAfterToggle = maxSelections === 1) => {
    if (disabled) return;

    const chosenOpt = options.find((o) => o.value === val) || selectedOptions.find((o) => o.value === val);
    if (chosenOpt) {
      setCachedOptionMap((prev) => new Map(prev).set(val, chosenOpt));
    }

    // Caso 1: Selección única (maxSelections === 1)
    if (maxSelections === 1) {
      onChange?.([val]);
      if (closeAfterToggle) {
        setOpen(false);
        setTimeout(() => {
          triggerRef.current?.focus();
        }, 20);
      }
      return;
    }

    // Caso 2: Selección múltiple con límite opcional
    const nextSet = new Set(selectedSet);
    if (nextSet.has(val)) {
      nextSet.delete(val);
    } else {
      if (maxSelections && nextSet.size >= maxSelections) {
        return; // Bloquea si ya alcanzó el máximo permitido
      }
      nextSet.add(val);
    }
    onChange?.(Array.from(nextSet) as T[]);
    if (closeAfterToggle) {
      setOpen(false);
      setTimeout(() => {
        triggerRef.current?.focus();
      }, 20);
    }
  };

  const removeTag = (val: T, e: React.MouseEvent) => {
    e.stopPropagation();
    if (disabled) return;
    const nextSet = new Set(selectedSet);
    nextSet.delete(val);
    onChange?.(Array.from(nextSet) as T[]);
  };

  const clearAll = (e: React.MouseEvent) => {
    e.stopPropagation();
    if (disabled) return;
    onChange?.([]);
  };

  const selectableValues = options
    .filter(option => !option.disabled)
    .slice(0, maxSelections || undefined)
    .map(option => option.value);
  const allSelectableSelected = selectableValues.length > 0
    && selectableValues.every(option => selectedSet.has(option));
  const someSelectableSelected = selectableValues.some(option => selectedSet.has(option));

  const toggleAll = () => {
    if (disabled) return;
    if (maxSelections === 1) return;
    if (selectedOnly || allSelectableSelected) {
      const selectableSet = new Set(selectableValues);
      onChange?.(value.filter(selectedValue => !selectableSet.has(selectedValue)));
      return;
    }
    const next = new Set(value);
    selectableValues.forEach(option => next.add(option));
    onChange?.(Array.from(next));
  };

  useEffect(() => {
    if (open) {
      const initialIdx = value.length > 0
        ? displayedOptions.findIndex((o) => o.value === value[0])
        : 0;
      setActiveIndex(initialIdx >= 0 ? initialIdx : (displayedOptions.length > 0 ? 0 : -1));
      setTimeout(() => {
        searchInputRef.current?.focus();
      }, 50);
    } else {
      setActiveIndex(-1);
      if (!isControlledSearch) {
        setInternalSearch('');
      }
    }
  }, [open, isControlledSearch]);

  useEffect(() => {
    if (!open) return;
    if (displayedOptions.length === 0) {
      setActiveIndex(-1);
    } else {
      setActiveIndex((prev) => {
        if (prev >= 0 && prev < displayedOptions.length) {
          return prev;
        }
        return 0;
      });
    }
  }, [displayedOptions, open]);

  // Scroll automático hacia el elemento activo navegando con teclado
  useEffect(() => {
    if (open && activeIndex >= 0 && itemRefs.current[activeIndex]) {
      itemRefs.current[activeIndex]?.scrollIntoView?.({
        block: 'nearest',
      });
    }
  }, [open, activeIndex]);

  // Conversión automática a items para ListSelectorModal
  const modalItems: ListSelectorItem[] = useMemo(() => {
    // La caché conserva etiquetas elegidas, no opciones disponibles de lecturas anteriores.
    const allKnown = new Map<T, MultiSelectOption<T>>();
    value.forEach(id => {
      const option = cachedOptionMap.get(id);
      if (option) allKnown.set(id, option);
    });
    options.forEach((opt) => allKnown.set(opt.value, opt));
    selectedOptions.forEach((opt) => allKnown.set(opt.value, opt));
    return Array.from(allKnown.values()).map((opt) => ({
      id: String(opt.value),
      name: opt.label,
      description: opt.description,
      badge: opt.badge,
      category: opt.group,
    }));
  }, [options, selectedOptions, cachedOptionMap, value]);

  const handleOpenModal = () => {
    if (disabled) return;
    setOpen(false);
    if (onExploreClick) {
      onExploreClick();
    } else {
      setIsModalOpen(true);
    }
  };

  const isSingleSelect = maxSelections === 1;
  const fitTags = maxVisibleTags === 'auto';
  const tagValues = fitTags ? value : value.slice(0, maxVisibleTags);
  const hiddenCount = value.length - tagValues.length;

  const handleTriggerKeyDown = (e: React.KeyboardEvent<HTMLDivElement>) => {
    if (disabled) {
      e.preventDefault();
      e.stopPropagation();
      return;
    }

    if (e.key === 'ArrowDown') {
      e.preventDefault();
      e.stopPropagation();
      if (!open) {
        setOpen(true);
        const initialIdx = value.length > 0
          ? displayedOptions.findIndex((o) => o.value === value[0])
          : 0;
        setActiveIndex(initialIdx >= 0 ? initialIdx : 0);
      } else {
        setActiveIndex((prev) =>
          displayedOptions.length > 0
            ? (prev < displayedOptions.length - 1 ? prev + 1 : 0)
            : -1
        );
      }
      setTimeout(() => {
        searchInputRef.current?.focus();
      }, 20);
      return;
    }

    if (e.key === 'ArrowUp') {
      e.preventDefault();
      e.stopPropagation();
      if (!open) {
        setOpen(true);
        setActiveIndex(displayedOptions.length > 0 ? displayedOptions.length - 1 : -1);
      } else {
        setActiveIndex((prev) =>
          displayedOptions.length > 0
            ? (prev <= 0 ? displayedOptions.length - 1 : prev - 1)
            : -1
        );
      }
      setTimeout(() => {
        searchInputRef.current?.focus();
      }, 20);
      return;
    }

    if (e.key === 'Enter' || e.key === ' ') {
      if (!open) {
        e.preventDefault();
        e.stopPropagation();
        setOpen(true);
        setTimeout(() => {
          searchInputRef.current?.focus();
        }, 20);
      }
      return;
    }

    if (e.key === 'Escape') {
      if (open) {
        e.preventDefault();
        e.stopPropagation();
        setOpen(false);
      }
      return;
    }

    // Tecla imprimible (letras, dígitos, caracteres) para ejecutar búsqueda y abrir de inmediato
    if (e.key.length === 1 && !e.ctrlKey && !e.metaKey && !e.altKey) {
      e.preventDefault();
      e.stopPropagation();
      const char = e.key;
      if (!open) {
        setOpen(true);
      }
      handleSearchChange(char);
      setTimeout(() => {
        if (searchInputRef.current) {
          searchInputRef.current.focus();
          const len = searchInputRef.current.value.length;
          searchInputRef.current.setSelectionRange(len, len);
        }
      }, 20);
      return;
    }
  };

  const handleSearchInputKeyDown = (e: React.KeyboardEvent<HTMLInputElement>) => {
    if (e.key === 'ArrowDown') {
      e.preventDefault();
      if (displayedOptions.length === 0) return;
      setActiveIndex((prev) => {
        if (prev < 0) return 0;
        return prev < displayedOptions.length - 1 ? prev + 1 : 0;
      });
      return;
    }

    if (e.key === 'ArrowUp') {
      e.preventDefault();
      if (displayedOptions.length === 0) return;
      setActiveIndex((prev) => {
        if (prev <= 0) return displayedOptions.length - 1;
        return prev - 1;
      });
      return;
    }

    if (e.key === 'Enter') {
      e.preventDefault();
      if (displayedOptions.length === 0) return;
      const targetIndex = activeIndex >= 0 && activeIndex < displayedOptions.length ? activeIndex : 0;
      const targetOption = displayedOptions[targetIndex];
      if (targetOption && !targetOption.disabled) {
        toggleOption(targetOption.value, isSingleSelect);
        if (isSingleSelect) {
          setOpen(false);
          setTimeout(() => {
            triggerRef.current?.focus();
          }, 20);
        }
      }
      return;
    }

    if (e.key === 'Escape') {
      e.preventDefault();
      setOpen(false);
      setTimeout(() => {
        triggerRef.current?.focus();
      }, 20);
      return;
    }

    if (e.key === 'Tab') {
      setOpen(false);
      return;
    }

    if (e.key === 'Backspace' && inputValue === '' && !isSingleSelect && value.length > 0) {
      const lastVal = value[value.length - 1];
      removeTag(lastVal, e as unknown as React.MouseEvent);
      return;
    }
  };

  const comboboxTrigger = (
    <Popover
      open={disabled ? false : open}
      onOpenChange={(next) => {
        if (!disabled) {
          setOpen(next);
        }
      }}
    >
      <PopoverTrigger asChild disabled={disabled}>
        <div
          ref={triggerRef}
          role="combobox"
          aria-label={title}
          aria-expanded={disabled ? false : open}
          aria-disabled={disabled}
          tabIndex={disabled ? -1 : 0}
          onPointerDown={(e) => {
            if (disabled) {
              e.preventDefault();
              e.stopPropagation();
              return;
            }
            window.dispatchEvent(new CustomEvent(COMBOBOX_OPEN_EVENT, { detail: instanceId }));
          }}
          onClick={(e) => {
            if (disabled) {
              e.preventDefault();
              e.stopPropagation();
            }
          }}
          onKeyDown={handleTriggerKeyDown}
          className={cn(
            'flex items-center justify-between !border font-normal text-primary-color transition-[color,box-shadow] outline-none',
            triggerVariant === 'tableFilter'
              ? `${filterPillClassName} w-auto py-0 shadow-none`
              : cn('min-h-9 w-full !rounded-md px-2.5 py-1 text-sm', !error && 'border-input-border-soft'),
            disabled
              ? cn('cursor-default opacity-60', triggerVariant === 'default' && 'bg-white')
              : cn('cursor-pointer', triggerVariant === 'default' && 'bg-white'),
            'focus-visible:border-ring focus-visible:ring-3 focus-visible:ring-ring/50',
            error && '!border-red-500 focus-visible:!border-red-500 focus-visible:!ring-red-500/20',
            className
          )}
        >
          {triggerIcon && (
            <span className="mr-2 inline-flex shrink-0 items-center text-secondary-color [&_svg]:size-4" aria-hidden="true">
              {triggerIcon}
            </span>
          )}
          <div className="flex flex-wrap items-center gap-1 min-w-0 flex-1">
            {triggerLabel && (
              <span className="shrink-0 font-medium text-primary-color">
                {triggerLabel}
              </span>
            )}
            {value.length === 0 ? (
              <span className={cn('text-muted-foreground select-none truncate', triggerVariant === 'tableFilter' ? 'text-xs' : 'text-sm')}>
                {placeholder}
              </span>
            ) : isSingleSelect ? (
              (() => {
                const singleVal = value[0];
                const opt = optionMap.get(singleVal) || cachedOptionMap.get(singleVal);
                const label = opt ? opt.label : String(singleVal);
                return (
                  <span className={cn('truncate text-primary-color font-normal select-none', triggerVariant === 'tableFilter' ? 'text-xs' : 'text-sm')}>
                    {label}
                  </span>
                );
              })()
            ) : (() => {
              const tags = tagValues.map((val) => {
                const opt = optionMap.get(val) || cachedOptionMap.get(val);
                const label = opt ? opt.label : String(val);
                const hasError = opt?.tone === 'danger';
                return (
                  <Pill
                    key={String(val)}
                    variant={hasError ? 'rose' : 'slate'}
                    size="xs"
                    className={cn('gap-1.5 pl-2 pr-1.5 font-normal inline-flex items-center', !fitTags && 'max-w-[180px]')}
                  >
                    <span className={cn('leading-none', !fitTags && 'truncate')}>{label}</span>
                    {!disabled ? (
                      <button
                        type="button"
                        onClick={(e) => removeTag(val, e)}
                        className="hover:text-red-500 rounded-full p-0 border-none bg-transparent cursor-pointer flex items-center justify-center text-secondary-color transition-colors shrink-0 leading-none -translate-y-[0.5px]"
                        aria-label={`Eliminar ${label}`}
                      >
                        <X className="size-2.5 stroke-[2.5]" />
                      </button>
                    ) : (
                      <span
                        aria-hidden="true"
                        data-selection-remove-spacer
                        className="invisible flex size-2.5 shrink-0 items-center justify-center"
                      >
                        <X className="size-2.5 stroke-[2.5]" />
                      </span>
                    )}
                  </Pill>
                );
              });
              return fitTags ? <FittedSelectionTags tags={tags} /> : (
                <>
                  {tags}
                  {hiddenCount > 0 && <HiddenSelectionCount count={hiddenCount} />}
                </>
              );
            })()}
          </div>

          <div className="flex items-center gap-0.5 shrink-0 ml-1">
            {isLoading && triggerVariant !== 'tableFilter' ? (
              <Loader2 className="size-3.5 text-secondary-color animate-spin shrink-0" />
            ) : (
              <ChevronDown className={cn('size-3.5 text-secondary-color transition-transform duration-150', open && 'rotate-180')} />
            )}
            {value.length > 0 && clearable && (disabled ? (
              <span
                aria-hidden="true"
                data-clear-selection-spacer
                className="invisible size-4 shrink-0"
              />
            ) : (
              <button
                type="button"
                onClick={clearAll}
                title="Limpiar selección"
                className={cn(filterPillRemoveButtonClassName, '!size-4 cursor-pointer')}
              >
                <X className="size-3" />
              </button>
            ))}
          </div>
        </div>
      </PopoverTrigger>

      <PopoverContent
        ref={popoverContentRef}
        onKeyDownCapture={handleInfiniteKeyDown}
        align="start"
        sideOffset={4}
        onOpenAutoFocus={(e) => {
          e.preventDefault();
          searchInputRef.current?.focus();
        }}
        onCloseAutoFocus={(e) => {
          if (triggerRef.current) {
            e.preventDefault();
            triggerRef.current.focus();
          }
        }}
        className="w-[var(--radix-popover-trigger-width)] min-w-[260px] max-w-[420px] p-0 bg-white border border-soft rounded-lg shadow-lg z-[99999] overflow-hidden"
      >
        {/* Barra de búsqueda */}
        {searchable && (
          <ComboboxSearchField
            ref={searchInputRef}
            value={inputValue}
            onChange={handleSearchChange}
            onKeyDown={handleSearchInputKeyDown}
            placeholder={searchPlaceholder}
            loading={isLoading || isDebouncing || isDebouncingInternal}
          />
        )}

        {/* Acciones globales de selección */}
        {(showSelectAll || showSelectedOnly) && !isSingleSelect && (
          <div className="flex items-center justify-between px-2.5 py-1.5 border-b border-soft text-[11px] font-semibold text-secondary-color bg-zinc-50 /50 select-none">
            {showSelectAll && <label className="flex cursor-pointer items-center gap-1.5 font-medium text-zinc-700 dark:text-zinc-300">
              <Checkbox
                checked={selectedOnly ? value.length > 0 : allSelectableSelected}
                indeterminate={!selectedOnly && !allSelectableSelected && someSelectableSelected}
                onCheckedChange={toggleAll}
                className="size-3.5"
              />
              <span>{selectedOnly || allSelectableSelected ? 'Deseleccionar todo' : 'Seleccionar todo'}</span>
            </label>}
            {showSelectedOnly && value.length > 0 && <button
              type="button"
              aria-pressed={selectedOnly}
              onClick={() => setSelectedOnly(current => !current)}
              className="text-zinc-700 dark:text-zinc-300 hover:text-primary-color hover:underline border-none bg-transparent cursor-pointer p-0 font-medium"
            >
              {selectedOnly ? 'Ver todo' : 'Ver seleccionadas'}
            </button>}
          </div>
        )}

        {/* Lista de opciones */}
        <div
          ref={listContainerRef}
          role="listbox"
          tabIndex={-1}
          {...infiniteScroll}
          className="max-h-60 overflow-y-auto p-1 sataxis-custom-scrollbar flex flex-col gap-0.5"
        >
          {(isLoading || isDebouncing || isDebouncingInternal) && displayedOptions.length === 0 ? (
            <div className="flex items-center justify-center min-h-[140px] text-secondary-color gap-2 text-xs">
              <Loader2 className="size-4 animate-spin" />
              <span>Cargando {entityName || 'opciones'}...</span>
            </div>
          ) : displayedOptions.length === 0 ? (
            <div className="flex flex-wrap items-center justify-center gap-x-1.5 gap-y-1 px-3 py-6 text-center text-xs text-secondary-color">
              <span>{inputValue ? 'No se encontraron opciones' : 'No hay opciones disponibles'}</span>
              {!inputValue && !disabled && emptyCreateAction && (
                <>
                  <span aria-hidden="true" className="opacity-50">·</span>
                  <EmptyEntityCreateLink action={emptyCreateAction} shortLabel />
                </>
              )}
            </div>
          ) : (
            displayedOptions.map((opt, index) => {
              const isSelected = selectedSet.has(opt.value);
              const isActive = index === activeIndex;
              const hasError = opt.tone === 'danger';
              const showsGroup = Boolean(opt.group) && displayedOptions[index - 1]?.group !== opt.group;
              return (
                <React.Fragment key={String(opt.value)}>
                  {showsGroup && (
                    <div className="sticky top-0 z-10 flex min-h-7 items-center bg-popover px-2.5 text-[11px] font-semibold text-primary-color">
                      {opt.group}
                    </div>
                  )}
                  <div
                    ref={(el) => {
                      itemRefs.current[index] = el;
                    }}
                    role="option"
                    aria-selected={isSelected}
                    data-active={isActive}
                    onMouseEnter={() => setActiveIndex(index)}
                    onClick={() => !opt.disabled && toggleOption(opt.value, true)}
                    className={cn(
                      'flex items-center justify-between gap-2 rounded-md px-2.5 py-1.5 text-xs cursor-pointer select-none outline-none transition-colors duration-100 ease-out',
                      isSelected
                        ? 'bg-zinc-100  font-semibold text-primary-color'
                        : 'hover:bg-[var(--background-muted,#f8fafc)] text-primary-color',
                      isActive && !isSelected && 'bg-zinc-100/90 text-primary-color /90',
                      isActive && isSelected && 'bg-zinc-200/80 text-primary-color dark:bg-zinc-700/80',
                      hasError && 'border border-rose-200 bg-rose-50 text-rose-800 hover:bg-rose-100',
                      opt.disabled && 'opacity-40 cursor-not-allowed hover:bg-transparent'
                    )}
                  >
                  <div className="flex items-center gap-2 min-w-0 flex-1">
                    {!isSingleSelect && (
                      <button
                        type="button"
                        aria-label={`${isSelected ? 'Deseleccionar' : 'Seleccionar'} ${opt.label}`}
                        aria-pressed={isSelected}
                        disabled={opt.disabled}
                        onClick={(event) => {
                          event.stopPropagation();
                          toggleOption(opt.value, false);
                        }}
                        className={cn(
                          'size-4 rounded border p-0 flex items-center justify-center transition-colors shrink-0',
                          isSelected
                            ? 'bg-zinc-900 border-zinc-900 text-white dark:bg-zinc-100 dark:border-zinc-100 dark:text-zinc-900'
                            : 'border-zinc-300 dark:border-zinc-700 bg-white ',
                          hasError && isSelected && 'bg-rose-600 border-rose-600 text-white'
                        )}
                      >
                        {isSelected && <Check className="size-3 stroke-[3]" />}
                      </button>
                    )}

                    {opt.icon && <span className="size-3.5 shrink-0 text-secondary-color">{opt.icon}</span>}

                    <div className="flex flex-col min-w-0 truncate">
                      <span className="truncate leading-tight">{opt.label}</span>
                      {opt.description && (
                        <span className="text-[10px] text-secondary-color truncate font-normal leading-tight">
                          {opt.description}
                        </span>
                      )}
                    </div>
                  </div>

                  {opt.badge && (
                    <Pill variant={hasError ? 'rose' : 'slate'} className="text-[10px] font-semibold shrink-0">
                      {opt.badge}
                    </Pill>
                  )}

                  {isSingleSelect && isSelected && (
                    <Check className="size-3.5 shrink-0 text-primary-color stroke-[2.5]" aria-hidden="true" />
                  )}
                  </div>
                </React.Fragment>
              );
            })
          )}
          {isFetchingNextPage && (
            <div className="flex items-center justify-center gap-1.5 border-t border-soft px-2.5 py-2 text-[11px] text-secondary-color">
              <Loader2 className="size-3 animate-spin" />
              Cargando más...
            </div>
          )}
        </div>
      </PopoverContent>
    </Popover>
  );

  if (!enableModalPicker) {
    return comboboxTrigger;
  }

  return (
    <div className="flex items-center gap-1.5 w-full">
      <div className="flex-1 min-w-0">{comboboxTrigger}</div>
      <TooltipIconButton
        tooltipText={`Explorar catálogo completo de ${entityName || title || placeholder}`}
        tooltipDisabled={isModalOpen}
        tooltipSuppressAfterClick
        onClick={handleOpenModal}
        disabled={disabled}
        size="xs"
        className="border border-soft rounded-lg shrink-0 h-9 px-2.5 hover:bg-[var(--background-muted)] flex items-center justify-center cursor-pointer"
      >
        <Maximize2 className="size-3.5" />
      </TooltipIconButton>

      {enableModalPicker && !onExploreClick && (
        <ListSelectorModal
          title={modalTitle || `Seleccionar ${entityName || 'elementos'}`}
          subtitle={modalDescription || `Catálogo completo con búsqueda y filtros`}
          isOpen={isModalOpen}
          onOpenChange={setIsModalOpen}
          items={modalItems}
          groupByCategory={groupByCategory}
          initialSelectedIds={value.map(String)}
          maxSelections={maxSelections}
          isLoading={isLoading}
          error={error}
          search={currentSearch}
          onSearchChange={handleSearchChange}
          remoteSearch={remoteSearch}
          totalItems={totalItems}
          hasNextPage={hasNextPage}
          isFetchingNextPage={isFetchingNextPage}
          fetchNextPage={fetchNextPage}
          emptyCreateAction={emptyCreateAction}
          onSave={(selectedIds) => {
            const nextValues = selectedIds.map((id) => {
              const matched = options.find((opt) => String(opt.value) === id);
              return matched ? matched.value : (id as T);
            });
            onChange?.(nextValues);
          }}
        />
      )}
    </div>
  );
}
