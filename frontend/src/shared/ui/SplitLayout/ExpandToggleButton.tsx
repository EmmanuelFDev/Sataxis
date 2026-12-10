import { Maximize2, Minimize2 } from 'lucide-react';
import { TooltipIconButton } from '@/components/TooltipIconButton';
import { cn } from '@/lib/utils';

export interface ExpandToggleButtonProps {
  expanded: boolean;
  onToggle: () => void;
  expandTooltip?: string;
  collapseTooltip?: string;
  className?: string;
  size?: 'xs' | 'sm' | 'md';
  disabled?: boolean;
}

/**
 * Componente toggle estandarizado para expandir/contraer vistas a pantalla completa o restaurar paneles
 */
export function ExpandToggleButton({
  expanded,
  onToggle,
  expandTooltip = 'Expandir a pantalla completa',
  collapseTooltip = 'Restaurar panel',
  className,
  size = 'xs',
  disabled = false,
}: ExpandToggleButtonProps) {
  return (
    <TooltipIconButton
      size={size}
      tooltipText={expanded ? collapseTooltip : expandTooltip}
      onClick={onToggle}
      disabled={disabled}
      className={cn(
        'transition-all duration-150',
        expanded && 'bg-[var(--background-muted,#f1f5f9)] text-[var(--text-primary-color,#0f172a)] font-medium shadow-2xs',
        className
      )}
      aria-label={expanded ? collapseTooltip : expandTooltip}
    >
      {expanded ? (
        <Minimize2 className="size-4 shrink-0" />
      ) : (
        <Maximize2 className="size-4 shrink-0" />
      )}
    </TooltipIconButton>
  );
}
