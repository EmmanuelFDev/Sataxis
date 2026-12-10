import * as React from "react";
import * as PopoverPrimitive from "@radix-ui/react-popover";
import { cn } from "@/lib/utils";
import {
  ExclusiveFloatingLayerProvider,
  useExclusiveFloatingLayer,
  useShouldSuppressFloatingLayerAutoFocus,
} from "@/components/ui/useExclusiveFloatingLayer";

type PopoverProps = React.ComponentProps<typeof PopoverPrimitive.Root>;

function Popover({ open, defaultOpen, onOpenChange, ...props }: PopoverProps) {
  const { id, ...floatingLayer } = useExclusiveFloatingLayer({ open, defaultOpen, onOpenChange });
  return <ExclusiveFloatingLayerProvider id={id}>
    <PopoverPrimitive.Root {...props} {...floatingLayer} />
  </ExclusiveFloatingLayerProvider>;
}
Popover.displayName = PopoverPrimitive.Root.displayName;

const PopoverTrigger = PopoverPrimitive.Trigger;

const PopoverAnchor = PopoverPrimitive.Anchor;

const PopoverContent = React.forwardRef<
  React.ComponentRef<typeof PopoverPrimitive.Content>,
  React.ComponentPropsWithoutRef<typeof PopoverPrimitive.Content>
>(({ className, align = "center", sideOffset = 4, onCloseAutoFocus, ...props }, ref) => {
  const suppressAutoFocus = useShouldSuppressFloatingLayerAutoFocus();
  return <PopoverPrimitive.Portal>
      <PopoverPrimitive.Content
        ref={ref}
        align={align}
        sideOffset={sideOffset}
        className={cn(
          "z-[99999] w-72 rounded-2xl border border-slate-200 bg-white text-slate-800 p-3 shadow-xl backdrop-blur-md outline-none data-[state=open]:animate-in data-[state=closed]:animate-out data-[state=closed]:fade-out-0 data-[state=open]:fade-in-0 data-[state=closed]:zoom-out-95 data-[state=open]:zoom-in-95 data-[side=bottom]:slide-in-from-top-2 data-[side=left]:slide-in-from-right-2 data-[side=right]:slide-in-from-left-2 data-[side=top]:slide-in-from-bottom-2",
          className
        )}
        onCloseAutoFocus={event => {
          if (suppressAutoFocus()) event.preventDefault();
          onCloseAutoFocus?.(event);
        }}
        {...props}
      />
    </PopoverPrimitive.Portal>;
});
PopoverContent.displayName = PopoverPrimitive.Content.displayName;

export { Popover, PopoverTrigger, PopoverContent, PopoverAnchor };
