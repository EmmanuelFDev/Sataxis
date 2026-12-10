import { UiTooltip } from '@/components/tooltip/tooltip';
import Button from '@/components/ui/AxisButton/Button';
import { LabeledCheckbox } from '@/components/ui/checkbox';
import { Popover, PopoverContent, PopoverTrigger } from '@/components/ui/popover';
import { cn } from '@/lib/utils';
import { ScrollMask } from '@/shared/ui/ScrollMask';
import { normalizeSearchText } from '@/shared/utils/textSearch';
import { Columns3, Loader2, Search, X } from 'lucide-react';
import { useEffect, useId, useState } from 'react';
import type { ReportColumn } from '../reportsCatalogTypes';

interface ReportColumnsActionProps {
  columns: ReportColumn[];
  selectedColumns: string[];
  defaultColumns?: string[];
  disabled?: boolean;
  onToggleColumn?: (key: string) => void;
  onApply: (selectedColumns: string[]) => void | Promise<void>;
}

export function ReportColumnsAction({
  columns,
  selectedColumns,
  defaultColumns,
  disabled = false,
  onApply,
}: ReportColumnsActionProps) {
  const [open, setOpen] = useState(false);
  const [draftColumns, setDraftColumns] = useState<string[]>(selectedColumns);
  const [search, setSearch] = useState('');
  const [applying, setApplying] = useState(false);
  const panelId = useId();

  useEffect(() => {
    if (!open) {
      setDraftColumns(selectedColumns);
      setSearch('');
    }
  }, [selectedColumns, open]);

  const handleOpenChange = (nextOpen: boolean) => {
    if (disabled) return;
    if (nextOpen) {
      setDraftColumns(selectedColumns);
    } else {
      setSearch('');
    }
    setOpen(nextOpen);
  };

  const selectedCount = columns.filter(column => draftColumns.includes(column.key)).length;
  const showSearch = columns.length >= 7;
  const normalizedSearch = normalizeSearchText(search);
  const visibleColumns = normalizedSearch
    ? columns.filter(
      column =>
        normalizeSearchText(column.label).includes(normalizedSearch) ||
        normalizeSearchText(column.key).includes(normalizedSearch)
    )
    : columns;

  const isDefault = Boolean(
    defaultColumns &&
    defaultColumns.length > 0 &&
    defaultColumns.length === draftColumns.length &&
    defaultColumns.every(key => draftColumns.includes(key))
  );

  const toggleDraftColumn = (key: string) => {
    const column = columns.find(item => item.key === key);
    if (!column || column.required) return;
    setDraftColumns(current => {
      const next = current.includes(key) ? current.filter(item => item !== key) : [...current, key];
      return next.length > 0 ? next : current;
    });
  };

  const handleReset = () => {
    if (!defaultColumns || defaultColumns.length === 0) return;
    setDraftColumns([...defaultColumns]);
  };

  const apply = async () => {
    setApplying(true);
    try {
      await onApply(draftColumns);
      setOpen(false);
    } finally {
      setApplying(false);
    }
  };

  return (
    <Popover open={open && !disabled} onOpenChange={handleOpenChange}>
      <UiTooltip text="Elegir las columnas visibles del reporte." disabled={open && !disabled} suppressAfterClick>
        <PopoverTrigger asChild>
          <Button
            variant="ghost"
            size="xs"
            disabled={disabled || applying}
            className="dashboard-action-btn gap-1 !px-2 text-xs font-medium text-secondary-color"
          >
            {applying ? <Loader2 className="size-3.5 animate-spin" /> : <Columns3 className="size-3.5" />}
            <span className="hidden lg:inline">Columnas</span>
          </Button>
        </PopoverTrigger>
      </UiTooltip>
      <PopoverContent
        side="bottom"
        align="end"
        sideOffset={6}
        collisionPadding={12}
        aria-labelledby={panelId}
        className="flex max-h-[min(460px,var(--radix-popover-content-available-height))] w-80 max-w-[calc(100vw-24px)] flex-col overflow-hidden border-soft text-primary-color"
      >
        <div className="shrink-0 flex items-start justify-between gap-2">
          <div>
            <p id={panelId} className="text-sm font-semibold text-primary-color">Columnas del reporte</p>
            <p className="mt-0.5 text-xs leading-relaxed text-secondary-color">Defina qué información se muestra en la tabla.</p>
          </div>
          <span className="shrink-0 text-xs text-secondary-color font-normal pt-0.5">
            {selectedCount} de {columns.length} columnas
          </span>
        </div>

        {showSearch && (
          <div className="relative mt-2 shrink-0">
            <Search className="pointer-events-none absolute left-2.5 top-1/2 size-3.5 -translate-y-1/2 text-placeholder-color" aria-hidden="true" />
            <input
              type="text"
              value={search}
              onChange={event => setSearch(event.target.value)}
              placeholder="Buscar columna..."
              aria-label="Buscar columna"
              className="h-7 w-full rounded-md border border-soft bg-zinc-50/50 pl-8 pr-7 text-xs text-primary-color placeholder:text-secondary-color outline-none transition-colors focus:border-primary-color/40 focus:bg-white /40 dark:focus:bg-zinc-900"
            />
            {search && (
              <button
                type="button"
                onClick={() => setSearch('')}
                className="absolute right-1.5 top-1/2 -translate-y-1/2 rounded-full p-0.5 text-secondary-color hover:text-primary-color"
                aria-label="Limpiar búsqueda"
              >
                <X className="size-3" aria-hidden="true" />
              </button>
            )}
          </div>
        )}

        <ScrollMask
          direction="vertical"
          fadeEdges="both"
          fadeSize="1.5rem"
          dynamic
          hideScrollbar={false}
          className="my-2 max-h-56 min-h-0 pr-1 sataxis-custom-scrollbar"
          contentClassName="py-0.5"
        >
          <fieldset aria-labelledby={panelId} className="px-0 pt-0 flex min-w-0 flex-col gap-0.5">
            {visibleColumns.length > 0 ? (
              visibleColumns.map(column => (
                <LabeledCheckbox
                  key={column.key}
                  label={
                    <span className="flex items-center gap-1.5 text-xs text-primary-color">
                      {column.label}
                      {column.required && (
                        <span className="text-[10px] font-normal text-secondary-color">(obligatoria)</span>
                      )}
                    </span>
                  }
                  checked={draftColumns.includes(column.key)}
                  disabled={column.required}
                  wrapperClassName={cn(
                    "rounded px-1.5 py-1 transition-colors select-none",
                    column.required ? "opacity-60 cursor-not-allowed" : "hover:bg-[var(--background-muted)] cursor-pointer"
                  )}
                  labelClassName="text-primary-color leading-snug cursor-pointer select-none"
                  onCheckedChange={() => toggleDraftColumn(column.key)}
                />
              ))
            ) : (
              <p className="py-4 text-center text-xs text-secondary-color">
                No se encontraron columnas.
              </p>
            )}
          </fieldset>
        </ScrollMask>

        <div className="flex shrink-0 items-center justify-end gap-2 border-t border-soft pt-2.5">
          <div className="flex items-center gap-1.5 shrink-0 justify-end">
            <Button
              type="button"
              variant="outline"
              size="sm"
              disabled={disabled || applying || isDefault}
              onClick={handleReset}
              className="gap-1 text-xs font-medium"
              title={isDefault ? 'Las columnas predeterminadas ya están seleccionadas' : 'Restablecer a las columnas predeterminadas'}
            >
              {/*  <RotateCcw className="size-3" /> */}
              Restablecer
            </Button>
            <Button
              variant="primary"
              size="sm"
              disabled={selectedCount === 0 || applying}
              onClick={() => void apply()}
            >
              {applying && <Loader2 className="size-3.5 animate-spin" />}
              Aplicar
            </Button>
          </div>
        </div>
      </PopoverContent>
    </Popover>
  );
}
