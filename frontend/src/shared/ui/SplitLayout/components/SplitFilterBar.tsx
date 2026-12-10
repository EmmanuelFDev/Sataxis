import type { ReactNode } from 'react';
import { ExpandableSearchInput } from '../../Inputs/ExpandableSearchInput';

export interface SplitFilterBarProps {
  filterSlot?: ReactNode;
  leftSlot?: ReactNode;
  searchSlot?: ReactNode;
  actionsSlot?: ReactNode;
  rightSlot?: ReactNode;
  search?: string;
  onSearchChange?: (val: string) => void;
  searchPlaceholder?: string;
  className?: string;
  variant?: 'default' | 'tab-header';
  hideOnMobile?: boolean;
  children?: ReactNode;
}
/**
 * Barra estandarizada de filtros y herramientas para layouts de grilla/tabla (SRP / Reutilización).
 */
export function SplitFilterBar({
  filterSlot,
  leftSlot,
  searchSlot,
  actionsSlot,
  rightSlot,
  search,
  onSearchChange,
  searchPlaceholder = 'Buscar...',
  className = '',
  variant = 'default',
  hideOnMobile = true,
  children,
}: SplitFilterBarProps) {
  const effectiveFilter = filterSlot ?? leftSlot;
  const effectiveActions = actionsSlot ?? rightSlot;
  const hasSearch = Boolean(searchSlot || (search !== undefined && onSearchChange));
  const hasContent = Boolean(effectiveFilter || effectiveActions || hasSearch || children);

  if (!hasContent) return null;

  const containerClassName = variant === 'tab-header'
    ? 'border-b border-[var(--table-border-color)] px-4 py-3'
    : 'layoutPadding-x';
  const rowPaddingClassName = variant === 'tab-header' ? 'py-0' : 'py-0.5';

  return (
    <div
      className={`${containerClassName} flex items-center justify-between w-full gap-3 shrink-0 ${hideOnMobile ? 'hidden md:flex' : 'flex'
        } ${className}`.trim()}
    >
      <div className={`flex items-center gap-2 min-w-0 overflow-x-auto no-scrollbar ${rowPaddingClassName}`}>
        {effectiveFilter}
      </div>
      <div className="flex items-center gap-2 shrink-0">
        {searchSlot ?? (
          search !== undefined && onSearchChange && (
            <ExpandableSearchInput
              value={search}
              onSearchChange={onSearchChange}
              placeholder={searchPlaceholder}
              expandTrigger="click"
              searchMode="debounce"
            />
          )
        )}
        {effectiveActions}
        {children}
      </div>
    </div>
  );
}

export default SplitFilterBar;
