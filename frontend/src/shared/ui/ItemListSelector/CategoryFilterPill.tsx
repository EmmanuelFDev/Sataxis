import { useEffect, useMemo, useState } from "react";
import { Popover, PopoverContent, PopoverTrigger } from "@/components/ui/popover";
import { cn } from "@/lib/utils";
import { normalizeSearchText } from "@/shared/utils/textSearch";
import type { ListSelectorItem } from "./ListSelector";

// ─── Icons ─────────────────────────────────────────────────────────────────
const PlusIcon = ({ className = "w-3 h-3" }: { className?: string }) => (
  <svg className={className} viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2.5" strokeLinecap="round" strokeLinejoin="round">
    <path d="M5 12h14" />
    <path d="M12 5v14" />
  </svg>
);

const SearchIcon = ({ className = "w-4 h-4" }: { className?: string }) => (
  <svg className={className} viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round">
    <circle cx="11" cy="11" r="8" /><path d="m21 21-4.3-4.3" />
  </svg>
);

const CrossIcon = ({ className = "w-3.5 h-3.5" }: { className?: string }) => (
  <svg className={className} viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round">
    <path d="M18 6 6 18" /><path d="m6 6 12 12" />
  </svg>
);

const CheckIcon = ({ className = "w-3.5 h-3.5" }: { className?: string }) => (
  <svg className={className} viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2.5" strokeLinecap="round" strokeLinejoin="round">
    <path d="M20 6 9 17l-5-5" />
  </svg>
);

export interface CategoryFilterPillProps {
  cat: string;
  label?: string;
  selectedCount: number;
  catItems: ListSelectorItem[];
  selectedIds: string[];
  disabled?: boolean;
  readOnly?: boolean;
  toggleItem: (id: string, isShift?: boolean) => void;
  deselectCategory: (cat: string) => void;
}

interface CategoryPopoverContentProps {
  cat: string;
  catItems: ListSelectorItem[];
  selectedIds: string[];
  readOnly?: boolean;
  toggleItem: (id: string, isShift?: boolean) => void;
  deselectCategory: (cat: string) => void;
}

function CategoryPopoverContent({
  cat,
  catItems,
  selectedIds,
  readOnly = false,
  toggleItem,
  deselectCategory,
}: CategoryPopoverContentProps) {
  const [popoverSearch, setPopoverSearch] = useState("");

  const selectedInCat = useMemo(
    () => catItems.filter((it) => selectedIds.includes(it.id)),
    [catItems, selectedIds]
  );
  const removableSelectedCount = useMemo(
    () => selectedInCat.filter((item) => !item.disabled).length,
    [selectedInCat],
  );

  const displayItems = useMemo(() => {
    if (!popoverSearch.trim()) {
      return selectedInCat;
    }
    const query = normalizeSearchText(popoverSearch);
    return selectedInCat.filter(
      (it) =>
        normalizeSearchText(it.name).includes(query) ||
        (it.secondaryText && normalizeSearchText(it.secondaryText).includes(query))
    );
  }, [selectedInCat, popoverSearch]);

  return (
    <PopoverContent
      align="start"
      sideOffset={6}
      data-category-popover-content="true"
      className="w-80 p-3 bg-white border border-slate-200 text-slate-800 shadow-xl rounded-2xl z-[99999] flex flex-col gap-2"
    >
      {/* Header */}
      <div className="flex items-center justify-between pb-2 border-b border-soft">
        <div className="flex items-center gap-1.5 min-w-0">
          <span className="text-xs font-bold text-slate-900 truncate">{cat}</span>
          <span className="text-xs text-placeholder-color px-0 py-0.5 rounded-full font-semibold shrink-0 whitespace-nowrap">
            {selectedInCat.length}
          </span>
        </div>

        {!readOnly && removableSelectedCount > 0 && (
          <button
            type="button"
            onClick={() => deselectCategory(cat)}
            className="text-xs text-placeholder-color hover:text-rose-700 hover:bg-rose-50 px-2 py-0.5 rounded-md transition-colors font-medium shrink-0 cursor-pointer bg-transparent border-0"
          >
            Deseleccionar todos
          </button>
        )}
      </div>

      {/* Buscador dentro del popover */}
      <div className="w-full h-8 bg-gray-50/80 border border-soft rounded-lg px-2.5 flex items-center gap-2">
        <SearchIcon className="w-3.5 h-3.5 text-placeholder-color shrink-0" />
        <input
          type="text"
          value={popoverSearch}
          onChange={(e) => setPopoverSearch(e.target.value)}
          placeholder={`Buscar...`}
          className="w-full bg-transparent px-0 text-xs text-slate-800 placeholder:text-placeholder-color outline-none"
        />
        {popoverSearch && (
          <button
            type="button"
            onClick={() => setPopoverSearch("")}
            className="text-placeholder-color hover:text-slate-600 p-0.5 rounded-full hover:bg-muted transition-colors shrink-0 cursor-pointer"
          >
            <CrossIcon className="w-3 h-3" />
          </button>
        )}
      </div>

      {/* Lista de ítems */}
      {displayItems.length === 0 ? (
        <div className="py-4 text-center text-xs text-placeholder-color italic">
          {popoverSearch
            ? `No se encontraron resultados para "${popoverSearch}"`
            : `Sin ítems seleccionados en ${cat}`}
        </div>
      ) : (
        <div className="max-h-48 overflow-y-auto sataxis-custom-scrollbar space-y-1">
          {displayItems.map((item) => {
            const isSelected = selectedIds.includes(item.id);
            const isDisabled = Boolean(item.disabled);
            const isInteractionLocked = readOnly || isDisabled;
            return (
              <div
                key={item.id}
                onClick={isInteractionLocked ? undefined : (e) => toggleItem(item.id, e.shiftKey)}
                aria-disabled={isDisabled || undefined}
                aria-readonly={readOnly || undefined}
                className={cn(
                  "flex items-center justify-between gap-2 px-2.5 py-1.5 min-h-[28px] rounded-lg w-full border text-xs transition-colors group",
                  isSelected
                    ? "bg-gray-50/50 border-soft text-slate-900 font-medium"
                    : "bg-gray-50/50 border-transparent text-slate-700 hover:bg-gray-100/70",
                  isDisabled
                    ? "cursor-not-allowed"
                    : readOnly
                      ? "cursor-default"
                      : "cursor-pointer",
                )}
              >
                <span className="truncate text-slate-900 font-medium text-xs leading-none flex-1 select-none">
                  {item.name}
                </span>

                <div className="flex items-center gap-1.5 shrink-0">
                  {item.compactStatusIndicator}
                  <div
                    className={cn(
                      "w-4 h-4 rounded flex items-center justify-center border transition-all shrink-0",
                      isSelected
                        ? isInteractionLocked
                          ? "bg-zinc-300 border-zinc-300 text-zinc-600 shadow-none"
                          : "bg-gray-900 border-zinc-900 text-white shadow-2xs"
                        : isInteractionLocked
                          ? "border-zinc-200 bg-zinc-100"
                          : "border-zinc-300 group-hover:border-zinc-400 bg-white",
                      isDisabled
                        ? "cursor-not-allowed opacity-65"
                        : readOnly
                          ? "cursor-default"
                          : "cursor-pointer",
                    )}
                  >
                    {isSelected && <CheckIcon className="w-3 h-3 stroke-[3]" />}
                  </div>
                </div>
              </div>
            );
          })}
        </div>
      )}
    </PopoverContent>
  );
}

export function CategoryFilterPill({
  cat,
  label,
  selectedCount,
  catItems,
  selectedIds,
  disabled,
  readOnly = false,
  toggleItem,
  deselectCategory,
}: CategoryFilterPillProps) {
  const [open, setOpen] = useState(false);
  const displayLabel = label ?? cat;

  useEffect(() => {
    if (!open) return;
    const handlePointerDownOutside = (e: PointerEvent) => {
      const target = e.target as HTMLElement | null;
      if (!target) return;
      if (
        !target.closest('[data-category-popover-content="true"]') &&
        !target.closest(`[data-category-pill-trigger="${cat}"]`)
      ) {
        setOpen(false);
      }
    };

    document.addEventListener("pointerdown", handlePointerDownOutside, true);
    return () => {
      document.removeEventListener("pointerdown", handlePointerDownOutside, true);
    };
  }, [open, cat]);

  return (
    <Popover open={open} onOpenChange={setOpen}>
      <PopoverTrigger asChild>
        <button
          type="button"
          disabled={disabled}
          data-category-pill-trigger={cat}
          className={cn(
            "h-7 shrink-0 px-2.5 rounded-full text-xs font-medium flex items-center gap-1.5 transition-all outline-none cursor-pointer border",
            selectedCount > 0
              ? "bg-slate-900 text-white border-slate-900 shadow-xs"
              : "bg-white text-slate-700 border-slate-200 hover:bg-gray-50 hover:border-slate-300",
            disabled && "opacity-50 cursor-not-allowed"
          )}
        >
          <span>{displayLabel}</span>
          {selectedCount > 0 ? (
            <span className="bg-white text-slate-900 text-[10px] font-bold px-1.5 py-0.2 rounded-full leading-tight">
              {selectedCount}
            </span>
          ) : (
            <PlusIcon className="w-3 h-3 text-placeholder-color" />
          )}
        </button>
      </PopoverTrigger>

      <CategoryPopoverContent
        cat={cat}
        catItems={catItems}
        selectedIds={selectedIds}
        readOnly={readOnly}
        toggleItem={toggleItem}
        deselectCategory={deselectCategory}
      />
    </Popover>
  );
}

export default CategoryFilterPill;
