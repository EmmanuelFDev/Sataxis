import { useEffect, useRef, type CSSProperties, type ReactNode } from "react";
import { useVirtualizer } from "@tanstack/react-virtual";
import { cn } from "@/lib/utils";
import { Loader } from "@/components/ui/Loaders/Loader";
import { parseHeightDimension } from "@/shared/ui/ItemListSelector/heightUtils";
import { useSelectorInfiniteScroll } from '@/shared/hooks/useSelectorInfiniteScroll';

export interface VirtualizedListProps<T> {
  /** Nombre accesible del área de scroll; conserva el acceso por teclado al terminar la carga. */
  ariaLabel?: string;
  items: T[];
  renderItem: (item: T, index: number, isScrolling: boolean) => ReactNode;
  getItemKey?: (item: T, index: number) => string | number;
  /** Altura estimada de cada elemento en píxeles (por defecto 44) */
  estimateSize?: number;
  /** Cantidad de elementos fuera de pantalla para pre-renderizar (por defecto 6) */
  overscan?: number;
  /** Clases de altura máxima (ej. "max-h-[380px]" o número en px) */
  maxHeight?: string | number;
  /** Clases de altura mínima o número en px */
  minHeight?: string | number;
  /** Clases de altura fija o número en px */
  height?: string | number;
  className?: string;
  style?: CSSProperties;
  /** Soporte de scroll infinito */
  hasNextPage?: boolean;
  isFetchingNextPage?: boolean;
  fetchNextPage?: () => void | Promise<any>;
  isLoading?: boolean;
  /** Clave que al cambiar resetea el scroll arriba */
  scrollResetKey?: any;
  /** Espaciado vertical entre elementos en píxeles (por defecto 8) */
  gap?: number;
  /** Elemento a mostrar cuando no hay items y no está cargando */
  emptyElement?: ReactNode;
}

/**
 * VirtualizedList:
 * Componente agnóstico de virtualización de alto rendimiento basado en `@tanstack/react-virtual`.
 * Renderiza en el DOM únicamente los elementos visibles en el viewport.
 */
export function VirtualizedList<T>({
  ariaLabel,
  items,
  renderItem,
  getItemKey,
  estimateSize = 44,
  overscan = 6,
  maxHeight,
  minHeight,
  height,
  className,
  style,
  hasNextPage = false,
  isFetchingNextPage = false,
  fetchNextPage,
  isLoading = false,
  scrollResetKey,
  gap = 8,
  emptyElement,
}: VirtualizedListProps<T>) {
  const parentRef = useRef<HTMLDivElement | null>(null);

  const isCompact = minHeight === 'compact' || maxHeight === 'compact';
  const parsedMin = parseHeightDimension(minHeight);
  const parsedMax = parseHeightDimension(maxHeight);
  const parsedHeight = parseHeightDimension(height);
  const targetHeight = parsedHeight.styleValue ?? (minHeight === 'auto' ? parsedMax.styleValue : undefined);

  const virtualizer = useVirtualizer({
    count: items.length,
    getScrollElement: () => parentRef.current,
    estimateSize: () => estimateSize,
    overscan,
    gap,
    getItemKey: getItemKey
      ? (index) => getItemKey(items[index], index)
      : (index) => (items[index] as any)?.id ?? index,
  });

  // Manejador de scroll infinito con proximidad de 3 elementos
  const infiniteScroll = useSelectorInfiniteScroll({ hasNextPage, isFetchingNextPage, isLoading, fetchNextPage, threshold: estimateSize * 3 });

  // Reset del scroll hacia arriba al cambiar la clave de reset (ej. búsqueda o categoría)
  useEffect(() => {
    if (parentRef.current && scrollResetKey !== undefined) {
      parentRef.current.scrollTop = 0;
      virtualizer.scrollToOffset(0);
    }
  }, [scrollResetKey, virtualizer]);


  if (items.length === 0 && !isLoading && !hasNextPage && emptyElement) {
    return <>{emptyElement}</>;
  }

  const virtualItems = virtualizer.getVirtualItems();
  const rowsToRender =
    virtualItems.length > 0 || items.length === 0
      ? virtualItems
      : items.map((item, index) => ({
          key: getItemKey ? getItemKey(item, index) : (item as any)?.id ?? index,
          index,
          start: index * (estimateSize + gap),
        }));

  return (
    <div
      ref={parentRef}
      role={ariaLabel ? 'region' : undefined}
      aria-label={ariaLabel}
      tabIndex={hasNextPage || ariaLabel ? 0 : undefined}
      {...infiniteScroll}
      className={cn(
        "overflow-y-auto sataxis-custom-scrollbar w-full relative pr-0.5",
        "min-h-0",
        isCompact || targetHeight !== undefined ? "flex-initial h-auto" : "h-full flex-1",
        parsedMin.className,
        parsedMax.className,
        parsedHeight.className,
        className
      )}
      style={{
        minHeight: isCompact ? undefined : parsedMin.styleValue,
        maxHeight: parsedMax.styleValue,
        height: isCompact ? undefined : targetHeight,
        ...style,
      }}
    >
      <div
        style={{
          height: `${virtualizer.getTotalSize() || items.length * (estimateSize + gap)}px`,
          minHeight: isCompact ? undefined : '100%',
          width: "100%",
          position: "relative",
        }}
      >
        {items.length === 0 && !isLoading && emptyElement}
        {rowsToRender.map((virtualRow) => {
          const item = items[virtualRow.index];
          if (!item) return null;

          return (
            <div
              key={virtualRow.key}
              data-index={virtualRow.index}
              ref={virtualizer.measureElement}
              style={{
                position: "absolute",
                top: 0,
                left: 0,
                width: "100%",
                transform: `translateY(${virtualRow.start}px)`,
              }}
            >
              {renderItem(item, virtualRow.index, virtualizer.isScrolling)}
            </div>
          );
        })}
      </div>


      {/* Indicador de carga de scroll infinito */}
      {isFetchingNextPage && (
        <div className="p-3 text-center text-xs text-placeholder-color flex items-center justify-center gap-2 border-t border-soft">
          <Loader type="spinner" size={16} withWrapper={false} />
          <span>Cargando más...</span>
        </div>
      )}
    </div>
  );
}

export default VirtualizedList;
