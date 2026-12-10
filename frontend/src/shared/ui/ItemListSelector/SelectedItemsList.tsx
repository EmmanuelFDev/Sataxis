import type { ReactNode } from 'react';
import { Loader } from '@/components/ui/Loaders/Loader';
import { cn } from '@/lib/utils';
import { FormLayout } from '@/shared/ui/FormLayout';
import { VirtualizedList } from '@/shared/ui/VirtualizedList';
import type { ListSelectorItem } from './ListSelector';
import { SelectorItemRow } from './SelectorItemRow';
import { SelectorPanel } from './SelectorPanel';
import { useAdaptiveFullscreenSelectorHeight } from './useAdaptiveFullscreenSelectorHeight';

export interface SelectedItemsListProps {
  items: ListSelectorItem[];
  label?: string;
  subtitle?: ReactNode;
  panelLabel?: string;
  emptyText?: string;
  emptyIcon?: ReactNode;
  minHeight?: string | number;
  maxHeight?: string | number;
  isLoading?: boolean;
  className?: string;
  renderItemTooltip?: (item: ListSelectorItem) => ReactNode | null;
  tooltipDelay?: number;
}
export function SelectedItemsList({
  items,
  label,
  subtitle,
  panelLabel = 'Agregados',
  emptyText = 'Sin elementos agregados',
  emptyIcon,
  minHeight = 'compact',
  maxHeight = 350,
  isLoading = false,
  className,
  renderItemTooltip,
  tooltipDelay = 400,
}: SelectedItemsListProps) {
  const adaptiveHeight = useAdaptiveFullscreenSelectorHeight({ maxHeight, hasPanelHeader: true });
  const usesFullscreenHeight = adaptiveHeight.height !== undefined;

  return (
    <div className={cn('flex min-h-0 w-full flex-col gap-3 text-slate-800', className)}>
      {(label || subtitle) && (
        <div className="flex flex-col gap-0.5">
          {label && <FormLayout.Title>{label}</FormLayout.Title>}
          {subtitle && <FormLayout.Subtitle>{subtitle}</FormLayout.Subtitle>}
        </div>
      )}
      <SelectorPanel
        label={panelLabel}
        count={items.length}
        minHeight={usesFullscreenHeight ? undefined : minHeight}
        maxHeight={adaptiveHeight.maxHeight}
        height={adaptiveHeight.height}
        scrollable={false}
        className="p-1 flex flex-col"
        hasItems={items.length > 0}
      >
        {isLoading && items.length === 0 ? (
          <div className="flex w-full flex-1 flex-col items-center justify-center gap-3 py-8 text-center text-xs text-placeholder-color">
            <Loader type="spinner" size={24} withWrapper={false} />
            <span>Cargando elementos...</span>
          </div>
        ) : items.length === 0 ? (
          <div className="flex w-full flex-1 flex-col items-center justify-center gap-2 py-8 text-center text-xs text-placeholder-color">
            {emptyIcon}
            <span>{emptyText}</span>
          </div>
        ) : (
          <VirtualizedList<ListSelectorItem>
            items={items}
            minHeight={!usesFullscreenHeight && (minHeight === 'compact' || maxHeight === 'compact') ? 'compact' : undefined}
            estimateSize={38}
            overscan={6}
            gap={3}
            renderItem={item => (
              <SelectorItemRow
                key={item.id}
                item={item}
                readOnly
                compactStatus
                tooltipContent={renderItemTooltip?.(item)}
                tooltipDelay={tooltipDelay}
              />
            )}
          />
        )}
      </SelectorPanel>
    </div>
  );
}
