import React from 'react';
import { UiTooltip } from './tooltip/tooltip';
import Button from './ui/AxisButton/Button';
import { cn } from '@/lib/utils';

interface TooltipIconButtonProps {
  children: React.ReactNode;
  tooltipText: string;
  disabled?: boolean;
  tooltipDisabled?: boolean;
  tooltipOnFocus?: boolean;
  tooltipSuppressAfterClick?: boolean;
  onClick?: (e: React.MouseEvent<HTMLButtonElement>) => void;
  size?: 'xs' | 'sm' | 'md' | 'lg';
  className?: string;
  triggerClassName?: string;
}

/**
 * Standard Tooltip Icon Button.
 * Used for compact top-level actions (export, favorite, etc.)
 * to keep sizes and padding uniform across the application.
 */
export const TooltipIconButton: React.FC<TooltipIconButtonProps> = ({
  children,
  tooltipText,
  disabled,
  tooltipDisabled = false,
  tooltipOnFocus = true,
  tooltipSuppressAfterClick = false,
  onClick,
  size = 'xs',
  className = '',
  triggerClassName = '',
}) => {
  return (
    <UiTooltip
      side="bottom"
      triggerClassName={cn(
        "pt-0 m-0 !w-fit !inline-flex outline-none focus:outline-none",
        triggerClassName,
        disabled && "cursor-not-allowed"
      )}
      align="end"
      text={tooltipText}
      disabled={tooltipDisabled}
      openOnFocus={tooltipOnFocus}
      suppressAfterClick={tooltipSuppressAfterClick}
    >
      <Button
        type="button"
        aria-label={tooltipText}
        disabled={disabled}
        size={size}
        variant="ghost"
        className={cn(
          "dashboard-action-btn bg-transparent text-secondary-color hover:text-primary-color group transition-colors outline-none focus:outline-none focus:ring-0 focus:ring-offset-0 focus-visible:outline-none focus-visible:ring-0 focus-visible:ring-offset-0",
          disabled && "!opacity-40 cursor-not-allowed pointer-events-none",
          className
        )}
        onClick={onClick}
        focusRing={false}
      >
        {children}
      </Button>
    </UiTooltip>
  );
};

export default TooltipIconButton;
