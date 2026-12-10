import { TooltipIconButton } from "@/components/TooltipIconButton";
import { cn } from "@/lib/utils";
import { SidePanel } from "@/shared/context/SidePanelContext";
import { Search, X } from "lucide-react";
import { useState, type ReactNode } from "react";
import { ListSelector, type ListSelectorProps } from "./ListSelector";

export interface SidePanelListSelectorProps extends Omit<ListSelectorProps, "className"> {
  /** Título a mostrar en la cabecera del SidePanel (ej: 'Catálogo', 'Tareas') */
  title?: ReactNode;
  /** Acciones adicionales en la cabecera derecha */
  headerActions?: ReactNode;
  /** Habilitar botón de búsqueda en el header */
  enableSearch?: boolean;
  className?: string;
}

/**
 * Componente compuesto de alto nivel que orquesta ListSelector dentro de un SidePanel.
 * Coloca el botón de búsqueda en SidePanel.Header y despliega el cajón del buscador
 * debajo del header, dejando el contenedor de la lista 100% limpio.
 */
export function SidePanelListSelector({
  title,
  headerActions,
  enableSearch = true,
  searchPlaceholder = "Buscar elemento...",
  search: controlledSearch,
  onSearchChange,
  items,
  variant = "minimal",
  hideActions = true,
  maxHeight,
  className,
  ...listProps
}: SidePanelListSelectorProps) {
  const [internalSearch, setInternalSearch] = useState("");
  const [isSearchOpen, setIsSearchOpen] = useState(false);

  const searchTerm = controlledSearch !== undefined ? controlledSearch : internalSearch;
  const handleSearchChange = (val: string) => {
    if (onSearchChange) onSearchChange(val);
    setInternalSearch(val);
  };

  const toggleSearch = () => {
    if (isSearchOpen) {
      setIsSearchOpen(false);
      handleSearchChange("");
    } else {
      setIsSearchOpen(true);
    }
  };

  return (
    <>
      {/* 1. Cabecera alineada a la altura de 36px de los Breadcrumbs */}
      <SidePanel.Header
        title={title}
        actions={
          <div className="flex items-center gap-1">
            {/* Botón Toggle de Búsqueda */}
            {enableSearch && (
              <TooltipIconButton
                size="xs"
                tooltipText={isSearchOpen ? "Ocultar buscador" : "Buscar"}
                onClick={toggleSearch}
                className={cn(
                  "relative transition-all duration-150",
                  isSearchOpen
                    ? "bg-[var(--background-muted,#f1f5f9)] text-[var(--text-primary-color,#0f172a)] font-medium shadow-2xs"
                    : "text-placeholder-color"
                )}
              >
                <div className="relative flex items-center justify-center">
                  <Search className="size-4 shrink-0" />
                  {Boolean(searchTerm?.trim()) && (
                    <span className="absolute -top-1 -right-1 size-1.5 rounded-full bg-blue-500 ring-2 ring-white dark:ring-zinc-900" />
                  )}
                </div>
              </TooltipIconButton>
            )}

            {headerActions}
          </div>
        }
      />

      {/* 2. Cajoncito de Búsqueda Desplegable inmediatamente debajo del Header */}
      {isSearchOpen && (
        <div className="border-b border-soft bg-zinc-50/70 /50 px-4 py-3 animate-in slide-in-from-top duration-150 shrink-0">
          <div className="w-full h-[32px] bg-white  border border-soft rounded-lg px-2.5 flex items-center gap-2 focus-within:ring-1 focus-within:ring-slate-900/15 shadow-2xs">
            <Search className="w-3.5 h-3.5 text-placeholder-color shrink-0" />
            <input
              type="text"
              value={searchTerm}
              onChange={(e) => handleSearchChange(e.target.value)}
              placeholder={searchPlaceholder}
              autoFocus
              className="w-full bg-transparent text-xs text-slate-800 dark:text-zinc-100 placeholder:text-placeholder-color outline-none"
            />
            {searchTerm && (
              <button
                type="button"
                onClick={() => handleSearchChange("")}
                className="text-placeholder-color hover:text-slate-600 p-0.5 rounded-full hover:bg-muted transition-colors shrink-0 cursor-pointer"
              >
                <X className="w-3.5 h-3.5" />
              </button>
            )}
          </div>
        </div>
      )}

      {/* 3. Contenedor de Lista Limpio sin SearchBar interna */}
      <SidePanel.Container className={className}>
        <ListSelector
          items={items}
          search={searchTerm}
          hideSearch={true}
          variant={variant}
          hideActions={hideActions}
          maxHeight={maxHeight}
          {...listProps}
        />
      </SidePanel.Container>
    </>
  );
}

export default SidePanelListSelector;
