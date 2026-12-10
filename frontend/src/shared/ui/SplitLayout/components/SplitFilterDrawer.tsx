import { cloneElement, isValidElement, memo, type ReactElement, type ReactNode } from 'react';
import { SearchInput } from '../../Inputs/ExpandableSearchInput';

export interface SplitFilterDrawerProps {
  isOpen: boolean;
  search?: string;
  onSearchChange?: (val: string) => void;
  searchPlaceholder?: string;
  searchSlot?: ReactNode;
  filterSlot?: ReactNode;
  className?: string;
}

/**
 * Cajón desplegable unificado de búsqueda y filtros para SplitLayout (Desktop Panel & Mobile Viewports).
 */
export const SplitFilterDrawer = memo(function SplitFilterDrawer({
  isOpen,
  search,
  onSearchChange,
  searchPlaceholder = 'Buscar...',
  searchSlot,
  filterSlot,
  className = '',
}: SplitFilterDrawerProps) {
  if (!isOpen) return null;

  const hasSearch = Boolean(searchSlot || (search !== undefined && onSearchChange));
  const hasFilter = Boolean(filterSlot);

  if (!hasSearch && !hasFilter) return null;

  return (
    <div
      className={`px-3 pb-2.5 pt-2 border-b border-soft backdrop-blur-xs flex flex-col gap-2 animate-in slide-in-from-top-2 duration-150 w-full shrink-0 z-10 ${className}`.trim()}
    >
      {/* 1. Buscador a ancho completo */}
      {hasSearch && (
        <div className="w-full">
          {isValidElement(searchSlot)
            ? cloneElement(searchSlot as ReactElement<{ variant?: string; autoFocus?: boolean }>, {
              variant: 'full',
              autoFocus: true,
            })
            : searchSlot ?? (
              <SearchInput
                variant="full"
                value={search ?? ''}
                onSearchChange={onSearchChange}
                placeholder={searchPlaceholder}
                autoFocus
              />
            )}
        </div>
      )}

      {/* 2. Filtros de categoría/estado con scroll horizontal fluido */}
      {hasFilter && (
        <div className="w-full flex items-center gap-1.5 overflow-x-auto py-0.5 no-scrollbar">
          {filterSlot}
        </div>
      )}
    </div>
  );
});

SplitFilterDrawer.displayName = 'SplitFilterDrawer';

export default SplitFilterDrawer;
