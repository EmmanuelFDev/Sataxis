import { SlidersHorizontal } from 'lucide-react';
import { TooltipIconButton } from '@/components/TooltipIconButton';
import { cn } from '@/lib/utils';

export interface AdvancedFiltersButtonProps {
  onClick: () => void;
  activeCount?: number;
  showText?: boolean;
  label?: string;
  disabled?: boolean;
  className?: string;
}

export function AdvancedFiltersButton({
  onClick,
  activeCount = 0,
  showText = false,
  label = 'Filtros avanzados',
  disabled = false,
  className,
}: AdvancedFiltersButtonProps) {
  const tooltipText = activeCount > 0 ? `${label} (${activeCount})` : label;

  return (
    <TooltipIconButton
      tooltipText={tooltipText}
      disabled={disabled}
      onClick={onClick}
      className={cn(
        'relative text-secondary-color hover:text-primary-color',
        showText && 'gap-1 !px-2 text-xs font-medium',
        className,
      )}
    >
      <SlidersHorizontal className="size-4 shrink-0" />
      {showText && <span>{label}</span>}
      {activeCount > 0 && (
        <span
          aria-hidden="true"
          className="absolute -right-1 -top-1 z-10 min-w-4 rounded-full bg-blue-600 px-1 text-[9px] font-bold leading-4 text-white"
        >
          {activeCount}
        </span>
      )}
    </TooltipIconButton>
  );
}
