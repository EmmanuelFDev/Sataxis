import type { ReactNode } from 'react';
import { cn } from '@/lib/utils';
import { SelectorPanel } from '@/shared/ui/ItemListSelector/SelectorPanel';
import { VirtualizedList } from '@/shared/ui/VirtualizedList/VirtualizedList';
import { Loader2 } from 'lucide-react';
import { useAdaptiveFullscreenSelectorHeight } from '@/shared/ui/ItemListSelector/useAdaptiveFullscreenSelectorHeight';

const DEFAULT_ITEM_LIST_MAX_HEIGHT = 340;

export interface ItemListOrEmptyProps<T> {
  items: T[];
  renderItem: (item: T, index: number) => ReactNode;
  getItemKey?: (item: T, index: number) => string | number;
  label?: string;
  headerRight?: ReactNode;
  headerExtra?: ReactNode;
  maxHeight?: string | number;
  minHeight?: string | number;
  estimateSize?: number;
  emptyMessage?: string;
  emptyIcon?: ReactNode;
  isLoading?: boolean;
  total?: number;
  hasNextPage?: boolean;
  isFetchingNextPage?: boolean;
  fetchNextPage?: () => void | Promise<void>;
  scrollResetKey?: string | number;
  loadingMessage?: string;
  compactEmpty?: boolean;
  className?: string;
  emptyClassName?: string;
}

/**
 * Componente agnóstico de UI para listas y estados vacíos:
 * - Si isLoading está activo: muestra el loader centrado sin contenedor con fondo distinto,
 *   usando animación pura de CSS para retrasar la aparición (300ms) con transición de opacidad y evitar flicker.
 * - Si no hay items (items.length === 0) y compactEmpty está activo (por defecto):
 *   conserva la cabecera habitual del panel y reemplaza únicamente el listado
 *   interno por un mensaje de vacío compacto y centrado.
 * - Si hay items: renderiza la lista virtualizada dentro de SelectorPanel.
 */
export function ItemListOrEmpty<T>({
  items,
  renderItem,
  getItemKey,
  label = 'Asignados',
  headerRight,
  headerExtra,
  maxHeight = DEFAULT_ITEM_LIST_MAX_HEIGHT,
  minHeight = 'compact',
  estimateSize = 48,
  emptyMessage = 'Sin elementos registrados.',
  emptyIcon,
  isLoading = false,
  total,
  hasNextPage = false,
  isFetchingNextPage = false,
  fetchNextPage,
  scrollResetKey,
  loadingMessage = 'Cargando elementos...',
  compactEmpty = true,
  className,
  emptyClassName,
}: ItemListOrEmptyProps<T>) {
  const adaptiveHeight = useAdaptiveFullscreenSelectorHeight({
    maxHeight: maxHeight === DEFAULT_ITEM_LIST_MAX_HEIGHT ? 'auto' : maxHeight,
    hasPanelHeader: true,
  });
  const usesFullscreenHeight = adaptiveHeight.height !== undefined;

  if (isLoading) {
    if (!usesFullscreenHeight) {
      return (
        <div
          className={cn(
            'flex-1 w-full min-h-[220px] flex flex-col items-center justify-center gap-3 text-xs text-secondary-color py-12 select-none sataxis-delayed-loader',
            emptyClassName || className,
          )}
        >
          <Loader2 className="size-6 animate-spin text-secondary-color" />
          {loadingMessage && <span className="text-xs text-secondary-color font-normal">{loadingMessage}</span>}
        </div>
      );
    }

    return (
      <SelectorPanel
        label={label}
        count={0}
        total={total ?? 0}
        headerRight={headerRight}
        headerExtra={headerExtra}
        height={adaptiveHeight.height}
        maxHeight={adaptiveHeight.maxHeight}
        minHeight={usesFullscreenHeight ? undefined : 220}
        scrollable={false}
        hasBorder
        className={cn('flex flex-col p-1.5', className)}
      >
        <div className={cn(
          'flex h-full w-full flex-1 flex-col items-center justify-center gap-3 py-12 text-xs text-secondary-color select-none sataxis-delayed-loader',
          emptyClassName,
        )}>
          <Loader2 className="size-6 animate-spin text-secondary-color" />
          {loadingMessage && <span className="text-xs text-secondary-color font-normal">{loadingMessage}</span>}
        </div>
      </SelectorPanel>
    );
  }

  if (compactEmpty && items.length === 0) {
    return (
      <SelectorPanel
        label={label}
        count={0}
        total={0}
        headerRight={headerRight}
        headerExtra={headerExtra}
        minHeight={usesFullscreenHeight ? undefined : 44}
        maxHeight={usesFullscreenHeight ? adaptiveHeight.maxHeight : 44}
        height={adaptiveHeight.height ?? 44}
        scrollable={false}
        hasBorder={false}
        hasItems={false}
        className={cn('!overflow-visible !p-0', className)}
      >
        <div
          className={cn(
            'flex min-h-[44px] w-full items-center justify-center gap-2 rounded-xl border border-soft bg-muted/10 p-3 px-4 text-center text-xs text-secondary-color',
            emptyClassName,
          )}
        >
          {emptyIcon}
          <span className="italic text-[11px]">{emptyMessage}</span>
        </div>
      </SelectorPanel>
    );
  }

  return (
    <SelectorPanel
      label={label}
      count={items.length}
      total={total ?? items.length}
      headerRight={headerRight}
      headerExtra={headerExtra}
      minHeight={usesFullscreenHeight ? undefined : minHeight}
      maxHeight={adaptiveHeight.maxHeight}
      height={adaptiveHeight.height}
      scrollable={false}
      hasBorder={true}
      className={cn('p-1.5 flex flex-col', className)}
      hasItems={items.length > 0}
    >
      {items.length === 0 ? (
        <div className="h-full w-full flex-1 text-center text-xs text-placeholder-color flex flex-col items-center justify-center gap-2 py-8">
          {emptyIcon}
          <span>{emptyMessage}</span>
        </div>
      ) : (
        <VirtualizedList
          items={items}
          renderItem={(item, index) => renderItem(item, index)}
          getItemKey={getItemKey}
          estimateSize={estimateSize}
          minHeight={!usesFullscreenHeight && (minHeight === 'compact' || maxHeight === 'compact') ? 'compact' : undefined}
          gap={4}
          hasNextPage={hasNextPage}
          isFetchingNextPage={isFetchingNextPage}
          fetchNextPage={fetchNextPage}
          scrollResetKey={scrollResetKey}
        />
      )}
    </SelectorPanel>
  );
}

export default ItemListOrEmpty;
