import * as React from "react";
import { MoreHorizontal } from "lucide-react";
import Button from "@/components/ui/AxisButton/Button";
import {
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuItem,
  DropdownMenuTrigger,
} from "@/components/ui/dropdown-menu";
import { cn } from "@/lib/utils";

export interface ActionMenuItem {
  icon?: React.ReactNode;
  label: string;
  onClick: (e: React.MouseEvent) => void;
  disabled?: boolean;
  danger?: boolean;
}

export interface ActionMenuPopoverProps {
  items: ActionMenuItem[];
  placement?: "top-right" | "bottom-right" | "top-left" | "bottom-left";
  triggerTitle?: string;
  triggerIcon?: React.ReactNode;
  triggerClassName?: string;
  className?: string;
  containerClassName?: string;
  zIndex?: number | string;
}

export function ActionMenuPopover({
  items,
  placement = "top-right",
  triggerTitle = "Acciones",
  triggerIcon = <MoreHorizontal size={13} />,
  triggerClassName = "h-6 w-6 p-0 flex items-center justify-center shrink-0 cursor-pointer",
  className,
  containerClassName,
  zIndex = 2147483647,
}: ActionMenuPopoverProps) {
  const [open, setOpen] = React.useState(false);
  const contentRef = React.useRef<HTMLDivElement>(null);
  const side = placement.startsWith("top") ? "top" : "bottom";
  const align = placement.endsWith("right") ? "end" : "start";

  React.useEffect(() => {
    if (open && contentRef.current) {
      const popperWrapper = contentRef.current.closest('[data-radix-popper-content-wrapper]') as HTMLElement | null;
      if (popperWrapper) {
        popperWrapper.style.zIndex = String(zIndex);
        popperWrapper.style.pointerEvents = 'auto';
      }
    }
  }, [open, zIndex]);

  return (
    <DropdownMenu modal={false} open={open} onOpenChange={setOpen}>
      <div className={cn("relative inline-flex items-center", containerClassName)}>
        <DropdownMenuTrigger asChild>
          <Button
            type="button"
            title={triggerTitle}
            variant="ghost"
            size="sm"
            className={`${triggerClassName} ${open ? "bg-slate-100  text-primary-color" : ""}`}
            onPointerDown={(event: React.PointerEvent) => event.stopPropagation()}
            onMouseDown={(event: React.MouseEvent) => event.stopPropagation()}
            onClick={(event: React.MouseEvent) => event.stopPropagation()}
          >
            {triggerIcon}
          </Button>
        </DropdownMenuTrigger>
        <DropdownMenuContent
          ref={contentRef}
          side={side}
          align={align}
          sideOffset={6}
          style={{ zIndex }}
          className={cn("action-menu-popover min-w-[140px] w-fit rounded-lg border border-soft bg-white p-1 shadow-xl", className)}
          onPointerDown={event => event.stopPropagation()}
          onClick={event => event.stopPropagation()}
        >
          {items.map((item, index) => (
            <DropdownMenuItem
              key={`${item.label}-${index}`}
              disabled={item.disabled}
              className={cn(
                "flex min-h-8 items-center gap-2 whitespace-nowrap rounded-md px-3 py-1.5 text-xs font-semibold text-secondary-color hover:bg-zinc-100 hover:text-primary-color focus:bg-zinc-100 focus:text-primary-color cursor-pointer w-full select-none",
                item.danger && "focus:bg-red-50 focus:text-red-700 hover:bg-red-50 hover:text-red-700",
              )}
              onSelect={event => {
                event.preventDefault();
                item.onClick(event as unknown as React.MouseEvent);
                setOpen(false);
              }}
              onClick={event => {
                event.preventDefault();
                event.stopPropagation();
                item.onClick(event);
                setOpen(false);
              }}
            >
              {item.icon && <span className="inline-flex size-4 shrink-0 items-center justify-center pointer-events-none">{item.icon}</span>}
              <span className="pointer-events-none">{item.label}</span>
            </DropdownMenuItem>
          ))}
        </DropdownMenuContent>
      </div>
    </DropdownMenu>
  );
}

export default ActionMenuPopover;
