import * as React from "react";
import * as SelectPrimitive from "@radix-ui/react-select";
import { useInfiniteSelectContext } from "./context";
import { useInfiniteScrollSentinel } from "@/shared/hooks/useInfiniteScrollSentinel";
import { cn } from "@/lib/utils";

export interface InfiniteScrollListBoxProps extends React.ComponentPropsWithoutRef<typeof SelectPrimitive.Viewport> {
  onScrollThreshold?: number;
}

export const InfiniteScrollListBox = React.forwardRef<
  React.ElementRef<typeof SelectPrimitive.Viewport>,
  InfiniteScrollListBoxProps
>(({ className, children, onScrollThreshold = 15, ...props }, ref) => {
  const { hasNextPage, isFetchingNextPage, fetchNextPage, isLoading } = useInfiniteSelectContext();
  const sentinelRef = useInfiniteScrollSentinel({
    hasNextPage,
    isFetchingNextPage,
    fetchNextPage,
    isLoading,
  });

  return (
    <SelectPrimitive.Viewport
      ref={ref}
      className={cn(
        "p-1.5 h-[var(--radix-select-trigger-height)] max-h-[220px] w-full min-w-[var(--radix-select-trigger-width)] overflow-y-auto outline-none focus:outline-none scroll-inline-scroll",
        className
      )}
      {...props}
    >
      <div className="flex flex-col items-stretch w-full space-y-0.5">
        {children}
      </div>

      {/* Sentinel for infinite scroll trigger */}
      <div ref={sentinelRef} style={{ height: "1px", width: "100%" }} />

      {/* Loading state indicator */}
      {isFetchingNextPage && (
        <div className="p-2 text-center text-xs text-muted-foreground border-t border-soft">
          Cargando más...
        </div>
      )}
    </SelectPrimitive.Viewport>
  );
});
InfiniteScrollListBox.displayName = "InfiniteScrollListBox";

export default InfiniteScrollListBox;
