import { useState, type ReactNode } from "react";
import { Check, MoreHorizontal, Search } from "lucide-react";
import { Popover, PopoverContent, PopoverTrigger } from "@/components/ui/popover";
import { Input } from "@/components/ui/input";
import { cn } from "@/lib/utils";
import { normalizeSearchText } from "@/shared/utils/textSearch";
import type { PillFilterOption, PillGroupVariant } from "./PillGroup";

export interface PillGroupOverflowProps {
  options: readonly PillFilterOption[];
  selectedValue: string;
  onChange?: (value: string) => void;
  resolveLabel: (option: PillFilterOption) => ReactNode;
  variant?: PillGroupVariant;
  minimal?: boolean;
  iconOnly?: boolean;
  buscador?: boolean;
  searchValue?: string;
  onSearchChange?: (value: string) => void;
  searchPlaceholder?: string;
  activeIndicator?: ReactNode;
}

export function PillGroupOverflow({
  options,
  selectedValue,
  onChange,
  resolveLabel,
  variant = "default",
  minimal = false,
  iconOnly = false,
  buscador = false,
  searchValue,
  onSearchChange,
  searchPlaceholder,
  activeIndicator,
}: PillGroupOverflowProps) {
  const [open, setOpen] = useState(false);
  const [localSearch, setLocalSearch] = useState("");
  const search = searchValue ?? localSearch;
  const normalizedSearch = normalizeSearchText(search);
  const visibleOptions = onSearchChange || !normalizedSearch
    ? options
    : options.filter(option => typeof option.label === "string"
      && normalizeSearchText(option.label).includes(normalizedSearch));
  const isSelected = options.some((o) => o.value === selectedValue);
  const selectedOption = options.find((o) => o.value === selectedValue);
  const selectedLabel = selectedOption ? resolveLabel(selectedOption) : undefined;
  const shouldRenderIconOnly = iconOnly || (!selectedOption || !isSelected);

  const tooltipText =
    isSelected && typeof selectedLabel === "string"
      ? `Filtro: ${selectedLabel}`
      : "Más opciones";

  const isSegmented = variant === "segmented";

  return (
    <Popover open={open} onOpenChange={setOpen}>
      <PopoverTrigger asChild>
        <button
          type="button"
          title={tooltipText}
          aria-label={tooltipText}
          aria-pressed={isSegmented ? isSelected : undefined}
          className={
            isSegmented
              ? cn(
                  "relative inline-flex shrink-0 cursor-pointer select-none items-center justify-center gap-1.5 whitespace-nowrap rounded-full border-0 bg-transparent px-3.5 py-1.5 text-sm font-medium outline-none transition-colors duration-150 focus-visible:ring-2 focus-visible:ring-zinc-900/20",
                  isSelected ? "text-white" : "text-zinc-600 hover:text-zinc-900",
                )
              : `pillFilterOption inline-flex items-center justify-center gap-1.5 shrink-0 ${isSelected ? " isSelected" : ""} ${
                  minimal
                    ? "bg-transparent border-transparent hover:bg-[var(--background-muted)] font-light"
                    : "font-normal"
                } !px-2.5 truncate cursor-pointer select-none`
          }
        >
          {isSegmented && isSelected && activeIndicator}
          <span className={cn("inline-flex items-center gap-1.5", isSegmented && "relative z-10")}>
            {isSelected && selectedOption && !shouldRenderIconOnly ? (
              <>
                {selectedOption.icon && (
                  <span className={cn("inline-flex items-center shrink-0", !isSegmented && "pillFilterIcon")}>
                    {selectedOption.icon}
                  </span>
                )}
                <span className="truncate max-w-[120px] font-medium">
                  {selectedLabel}
                </span>
                <MoreHorizontal className="w-3.5 h-3.5 opacity-60 shrink-0" />
              </>
            ) : (
              <MoreHorizontal className="w-4 h-4 shrink-0" />
            )}
          </span>
        </button>
      </PopoverTrigger>
      <PopoverContent
        align="start"
        sideOffset={6}
        className="w-52 p-1.5 rounded-xl border border-soft bg-white dark:bg-zinc-900 shadow-xl flex flex-col gap-0.5 z-50 select-none outline-none animate-in fade-in zoom-in-95 duration-100"
      >
        {buscador && (
          <div className="relative shrink-0 px-0.5 pb-1">
            <Search aria-hidden="true" className="pointer-events-none absolute left-2.5 top-1/2 size-3.5 -translate-y-[calc(50%+2px)] text-secondary-color" />
            <Input
              autoFocus
              aria-label="Buscar opciones"
              value={search}
              placeholder={searchPlaceholder ?? "Buscar..."}
              className="h-8 pl-7 text-xs"
              onChange={event => {
                setLocalSearch(event.target.value);
                onSearchChange?.(event.target.value);
              }}
            />
          </div>
        )}
        <div className="max-h-[230px] overflow-y-auto overscroll-contain">
          {visibleOptions.map((option, index) => {
            const isItemActive = option.value === selectedValue;
            const optionLabel = resolveLabel(option);
            return (
              <button
                key={index}
                type="button"
                onClick={() => {
                  onChange?.(option.value);
                  option.onClick?.();
                  setOpen(false);
                }}
                className={`w-full px-2.5 py-1.5 rounded-lg text-xs flex items-center justify-between text-left transition-colors cursor-pointer ${isItemActive
                  ? "bg-zinc-100 text-primary-color font-semibold"
                  : "text-secondary-color hover:text-primary-color hover:bg-zinc-50 dark:hover:bg-zinc-800/60 font-medium"
                  }`}
              >
                <div className="flex items-center gap-2 min-w-0">
                  {option.icon && (
                    <span className="shrink-0 [&_svg]:size-3.5 text-primary-color">
                      {option.icon}
                    </span>
                  )}
                  <div className="flex flex-col min-w-0">
                    <span className="truncate">{optionLabel}</span>
                    {option.description && (
                      <span className="text-[10px] text-secondary-color truncate">
                        {option.description}
                      </span>
                    )}
                  </div>
                </div>
                {isItemActive && (
                  <Check className="w-3.5 h-3.5 text-primary-color dark:text-zinc-100 shrink-0 stroke-[2.5]" />
                )}
              </button>
            );
          })}
          {visibleOptions.length === 0 && <p className="px-2 py-3 text-center text-xs text-secondary-color">Sin opciones</p>}
        </div>
      </PopoverContent>
    </Popover>
  );
}
