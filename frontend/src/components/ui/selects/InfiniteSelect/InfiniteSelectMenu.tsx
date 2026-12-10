import * as React from "react";
import * as SelectPrimitive from "@radix-ui/react-select";
import { cn } from "@/lib/utils";
import { useInfiniteSelectContext } from "./context";

export interface InfiniteSelectMenuProps extends React.ComponentPropsWithoutRef<typeof SelectPrimitive.Content> {
  searchPlaceholder?: string;
  searchable?: boolean;
}

export const InfiniteSelectMenu = React.forwardRef<
  React.ElementRef<typeof SelectPrimitive.Content>,
  InfiniteSelectMenuProps
>(({ className, children, position = "popper", searchPlaceholder = "Buscar...", searchable = true, ...props }, ref) => {
  const { searchTerm, setSearchTerm, isLoading } = useInfiniteSelectContext();
  const inputRef = React.useRef<HTMLInputElement>(null);

  React.useEffect(() => {
    if (searchable) {
      // Keep focus locked to the search input when items change or reload,
      // using a setTimeout to run after Radix UI's synchronous internal layout/focus changes.
      const timer = setTimeout(() => {
        inputRef.current?.focus();
      }, 0);
      return () => clearTimeout(timer);
    }
  }, [children, isLoading, searchable]);

  return (
    <SelectPrimitive.Content
      ref={ref}
      className={cn(
        "relative z-[9999] max-h-96 min-w-[8rem] overflow-hidden rounded-xl border border-soft bg-popover text-popover-foreground shadow-sm data-[state=open]:animate-in data-[state=closed]:animate-out data-[state=closed]:fade-out-0 data-[state=open]:fade-in-0 data-[state=closed]:zoom-out-95 data-[state=open]:zoom-in-95 data-[side=bottom]:slide-in-from-top-2 data-[side=left]:slide-in-from-right-2 data-[side=right]:slide-in-from-left-2 data-[side=top]:slide-in-from-bottom-2",
        position === "popper" &&
        "data-[side=bottom]:translate-y-1 data-[side=left]:-translate-x-1 data-[side=right]:translate-x-1 data-[side=top]:-translate-y-1",
        className
      )}
      position={position}
      {...props}
    >
      {/* Sticky Search Input */}
      {searchable && (
        <div
          className="p-2 border-b border-soft sticky top-0 bg-popover z-20"
          onPointerDown={(e) => e.stopPropagation()}
          onMouseDown={(e) => e.stopPropagation()}
        >
          <input
            ref={inputRef}
            type="text"
            placeholder={searchPlaceholder}
            value={searchTerm}
            onChange={(e) => setSearchTerm(e.target.value)}
            className="w-full h-8 px-2 text-md rounded border border-input-border-soft outline-none focus:border-slate-500 bg-background text-foreground"
            onKeyDown={(e) => {
              // Prevent Radix UI select keys from intercepting input typing
              e.stopPropagation();
            }}
            autoFocus
          />
        </div>
      )}

      {children}

    </SelectPrimitive.Content>
  );
});
InfiniteSelectMenu.displayName = "InfiniteSelectMenu";

export default InfiniteSelectMenu;
