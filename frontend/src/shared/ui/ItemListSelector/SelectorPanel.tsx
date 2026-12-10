import { useContext, type CSSProperties, type ReactNode } from "react";
import { cn } from "@/lib/utils";
import { FormLayout } from "@/shared/ui/FormLayout";
import { Loader } from "@/components/ui/Loaders/Loader";
import { SplitLayoutContext } from "@/shared/ui/SplitLayout/SplitLayoutContext";
import { parseHeightDimension } from "./heightUtils";
import { useSelectorInfiniteScroll } from '@/shared/hooks/useSelectorInfiniteScroll';

export interface SelectorPanelProps {
  children: ReactNode;
  label?: string;
  count?: number;
  total?: number;
  headerRight?: ReactNode;
  headerExtra?: ReactNode;
  maxHeight?: string | number;
  minHeight?: string | number;
  height?: string | number;
  className?: string;
  style?: CSSProperties;
  hasBorder?: boolean;
  hasNextPage?: boolean;
  isFetchingNextPage?: boolean;
  fetchNextPage?: () => void | Promise<any>;
  isLoading?: boolean;
  hasItems?: boolean;
  scrollable?: boolean;
}

/**
 * Reusable container panel with optional header, border, and infinite scroll support.
 */
export function SelectorPanel({
  children,
  label,
  count,
  total,
  headerRight,
  headerExtra,
  minHeight,
  maxHeight,
  height,
  className,
  style,
  hasBorder = true,
  hasNextPage = false,
  isFetchingNextPage = false,
  fetchNextPage,
  isLoading = false,
  scrollable = true,
}: SelectorPanelProps) {
  const splitLayout = useContext(SplitLayoutContext);
  const isBoundedModal = splitLayout?.layoutMode === 'modal' && !splitLayout?.isNavigatedView && !splitLayout?.isMaximized;
  const hasHeader = label !== undefined || headerRight !== undefined || headerExtra !== undefined;

  const isCompact = minHeight === 'compact' || maxHeight === 'compact';
  const parsedMin = parseHeightDimension(minHeight);
  const parsedMax = parseHeightDimension(maxHeight);
  const parsedHeight = parseHeightDimension(height);
  const targetHeight = parsedHeight.styleValue ?? (minHeight === 'auto' ? parsedMax.styleValue : undefined);
  const sizesToContent = isCompact || targetHeight !== undefined;

  const infiniteScroll = useSelectorInfiniteScroll({
    hasNextPage: scrollable && hasNextPage, isFetchingNextPage, isLoading, fetchNextPage,
  });

  return (
    <div
      className={cn(
        "flex min-h-0 min-w-0 w-full flex-col gap-2 self-stretch",
        sizesToContent ? "flex-initial" : "flex-1 h-full"
      )}
    >
      {/* Optional Panel Header */}
      {hasHeader && (
        <div className="flex items-center justify-between gap-2 min-h-[32px] shrink-0">
          <div className="flex items-baseline gap-1.5">
            {label && (
              <FormLayout.Title as="span" className="leading-none m-0">
                {label}
              </FormLayout.Title>
            )}
            {(total !== undefined || count !== undefined) && (
              <span className="text-xs text-placeholder-color font-medium tabular-nums select-none">
                {total !== undefined ? total : count}
              </span>
            )}
            {headerExtra}
          </div>
          {headerRight}
        </div>
      )}

      {/* Container Body */}
      <div
        {...infiniteScroll}
        tabIndex={scrollable && hasNextPage ? 0 : undefined}
        className={cn(
          hasBorder && "shadow-inner bg-slate-50/50 border border-slate-200/80 rounded-2xl",
          "min-h-0 w-full",
          sizesToContent ? "flex-initial" : isBoundedModal ? "flex-[1_1_0px]" : "flex-1",
          scrollable
            ? "overflow-y-auto sataxis-custom-scrollbar space-y-2 p-2"
            : "overflow-hidden flex flex-col p-1.5",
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
        {children}

        {/* Loading state indicator */}
        {isFetchingNextPage && (
          <div className="p-3 text-center text-xs text-placeholder-color flex items-center justify-center gap-2 border-t border-soft">
            <Loader type="spinner" size={16} withWrapper={false} />
            <span>Cargando más...</span>
          </div>
        )}
      </div>
    </div>
  );
}

