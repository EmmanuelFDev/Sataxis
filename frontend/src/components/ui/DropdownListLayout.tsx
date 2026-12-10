import React from "react";
import { cn } from "@/lib/utils";
import { Search, ChevronDown } from "lucide-react";
import Button from "@/components/ui/AxisButton/Button";
import { UiTooltip } from "@/components/tooltip/tooltip";
import { DropdownMenuItem } from "./dropdown-menu";

export const DropdownListMenuContext = React.createContext(false);

interface ContainerProps extends React.HTMLAttributes<HTMLDivElement> {
  children: React.ReactNode;
  className?: string;
}

/**
 * Agnostic UI Container for Menu and Dropdown List Popovers.
 */
export const DropdownListContainer = React.forwardRef<HTMLDivElement, ContainerProps>(
  ({ children, className, ...props }, ref) => {
    return (
      <div
        ref={ref}
        className={cn(
          "w-full max-w-full bg-popover border border-soft shadow-lg rounded-lg overflow-hidden p-0",
          className
        )}
        {...props}
      >
        {children}
      </div>
    );
  }
);
DropdownListContainer.displayName = "DropdownListContainer";

export interface DropdownListTitleProps {
  title: string;
  className?: string;
}

/**
 * Agnostic UI Title Header for Menu and Dropdown Popovers.
 */
export const DropdownListTitle: React.FC<DropdownListTitleProps> = ({ title, className }) => {
  return (
    <div className={cn("px-3 py-2 text-xs font-semibold text-secondary-color border-b border-soft", className)}>
      {title}
    </div>
  );
};

export interface DropdownListSearchProps {
  value: string;
  onChange: (val: string) => void;
  placeholder?: string;
  className?: string;
}

/**
 * Agnostic UI Search Input Header for Menu and Dropdown Popovers.
 */
export const DropdownListSearch: React.FC<DropdownListSearchProps> = ({
  value,
  onChange,
  placeholder = "Buscar...",
  className,
}) => {
  return (
    <div className={cn("px-3 py-1.5 border-b border-soft flex items-center gap-2", className)}>
      <Search className="h-3.5 w-3.5 text-secondary-color shrink-0" />
      <input
        type="text"
        value={value}
        onChange={(e) => onChange(e.target.value)}
        onClick={(e) => e.stopPropagation()}
        onKeyDown={(e) => e.stopPropagation()}
        placeholder={placeholder}
        className="w-full text-xs bg-transparent border-none outline-none focus:outline-none text-primary-color placeholder:text-secondary-color/70"
      />
    </div>
  );
};

export interface DropdownListBodyProps extends React.HTMLAttributes<HTMLDivElement> {
  children: React.ReactNode;
  className?: string;
}

/**
 * Agnostic UI Items Body Wrapper for Menu and Dropdown Popovers.
 */
export const DropdownListBody: React.FC<DropdownListBodyProps> = ({ children, className, ...props }) => {
  return (
    <div className={cn("p-1 w-full", className)} {...props}>
      {children}
    </div>
  );
};

export interface DropdownTriggerButtonProps extends React.ButtonHTMLAttributes<HTMLButtonElement> {
  open?: boolean;
  className?: string;
  dimension?: number;
}

/**
 * Agnostic UI Trigger Button for Table Actions and Filter System.
 */
export const DropdownTriggerButton = React.forwardRef<HTMLButtonElement, DropdownTriggerButtonProps>(
  ({ open, className, children, dimension = 32, ...props }, ref) => {
    return (
      <button
        ref={ref}
        type="button"
        style={{ width: `${dimension}px`, height: `${dimension}px`, minWidth: `${dimension}px`, maxWidth: `${dimension}px` }}
        className={cn(
          "dashboard-action-btn flex items-center justify-center rounded-lg transition-all duration-200 outline-none focus:outline-none shrink-0 cursor-pointer",
          open
            ? "border border-soft bg-muted text-primary-color"
            : "border border-transparent bg-transparent hover:bg-muted/90 hover:border-soft text-secondary-color",
          className
        )}
        {...props}
      >
        {children}
      </button>
    );
  }
);
DropdownTriggerButton.displayName = "DropdownTriggerButton";

export interface DropdownTriggerPillProps extends React.ButtonHTMLAttributes<HTMLButtonElement> {
  open?: boolean;
  icon?: React.ReactNode;
  label?: React.ReactNode;
  showChevron?: boolean;
  className?: string;
}

/**
 * Agnostic UI Trigger Pill Button for Filters, Table Visibility Columns, and Toolbars.
 */
export const DropdownTriggerPill = React.forwardRef<HTMLButtonElement, DropdownTriggerPillProps>(
  ({ open, icon, label, showChevron = true, className, children, ...props }, ref) => {
    return (
      <button
        ref={ref}
        type="button"
        className={cn(
          "inline-flex items-center justify-center gap-1.5 min-h-[32px] px-2.5 rounded-lg text-xs font-medium transition-all duration-200 outline-none focus:outline-none border shrink-0 cursor-pointer",
          open
            ? "border-soft bg-accent/50 text-primary-color"
            : "border-transparent bg-transparent hover:bg-muted/90 hover:border-soft text-secondary-color",
          className
        )}
        {...props}
      >
        {icon}
        {label && <span>{label}</span>}
        {children}
        {showChevron && <ChevronDown className="w-3.5 h-3.5 opacity-70 shrink-0" />}
      </button>
    );
  }
);
DropdownTriggerPill.displayName = "DropdownTriggerPill";

export interface DropdownListFooterProps {
  onReset?: () => void;
  onApply?: () => void;
  resetText?: string;
  applyText?: string;
  children?: React.ReactNode;
  className?: string;
}

/**
 * Agnostic UI Footer for Dropdown Menus with Action Buttons (Reset, Apply, etc.).
 */
export const DropdownListFooter: React.FC<DropdownListFooterProps> = ({
  onReset,
  onApply,
  resetText = "Reiniciar",
  applyText = "Aplicar",
  children,
  className,
}) => {
  return (
    <div className={cn("flex justify-end gap-2 p-2 border-t border-soft", className)}>
      {children || (
        <>
          {onReset && (
            <Button size="xs" variant="outline" onClick={onReset}>
              {resetText}
            </Button>
          )}
          {onApply && (
            <Button size="xs" variant="primary" onClick={onApply}>
              <div className="text-xs">{applyText}</div>
            </Button>
          )}
        </>
      )}
    </div>
  );
};

export type HeaderMode = "none" | "search" | "title";

export interface DropdownListItemProps {
  label: React.ReactNode;
  secondaryLabel?: React.ReactNode;
  icon?: React.ReactNode;
  isSelected?: boolean;
  isDisabled?: boolean;
  disabledReason?: string;
  isDanger?: boolean;
  onClick?: (e: React.MouseEvent) => void;
  className?: string;
}

/**
 * Agnostic UI Dropdown List Item Component.
 * Pure agnostic item rendering without hardcoded domain dependencies.
 */
export function DropdownListItem({
  label,
  secondaryLabel,
  icon,
  isSelected,
  isDisabled,
  disabledReason,
  isDanger,
  onClick,
  className,
}: DropdownListItemProps) {
  const inMenu = React.useContext(DropdownListMenuContext);
  const itemClass = cn(
        "group flex items-center gap-2 w-full px-3 py-1.5 rounded-md text-xs transition-colors duration-150 outline-none focus:outline-none cursor-pointer text-left select-none whitespace-nowrap",
        isDanger
          ? "text-secondary-color hover:bg-red-50 hover:text-red-700"
          : "text-secondary-color hover:bg-zinc-100 hover:text-zinc-900",
        isSelected && "bg-accent/60 font-medium text-primary-color",
        isDisabled && "opacity-50 cursor-not-allowed pointer-events-none",
        className,
  );
  const content = (
    <>
      {icon && (
        <span
          className={cn(
            "inline-flex items-center justify-center w-4 h-4 shrink-0 transition-colors",
            isDanger
              ? "text-secondary-color group-hover:text-red-600"
              : "text-secondary-color group-hover:text-zinc-900"
          )}
        >
          {icon}
        </span>
      )}
      <span
        className={cn(
          "truncate flex-1 font-semibold leading-none transition-colors",
          isDanger
            ? "text-secondary-color group-hover:text-red-700"
            : "text-secondary-color group-hover:text-primary-color"
        )}
      >
        {label}
      </span>
      {secondaryLabel && (
        <span className="truncate opacity-60 text-xs font-normal leading-none">{secondaryLabel}</span>
      )}
    </>
  );
  const item = inMenu
    ? <DropdownMenuItem disabled={isDisabled} className={itemClass} onClick={onClick}>{content}</DropdownMenuItem>
    : <button type="button" role="option" aria-selected={isSelected} disabled={isDisabled}
        className={itemClass} onClick={onClick}>{content}</button>;

  if (isDisabled && disabledReason) {
    return (
      <UiTooltip
        text={disabledReason}
        side="left"
        align="center"
        delay={200}
        triggerClassName="flex w-full cursor-not-allowed"
      >
        {item}
      </UiTooltip>
    );
  }

  return item;
}

export default DropdownListContainer;
