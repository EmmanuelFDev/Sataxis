import { ListChecks } from 'lucide-react';
import { useCallback, useState } from 'react';
import { TooltipIconButton } from '@/components/TooltipIconButton';
import { cn } from '@/lib/utils';

export interface MultiSelectToggleButtonProps {
  /** Indica si la selección múltiple está activa */
  active: boolean;
  /** Callback ejecutado al alternar el estado del botón */
  onToggle?: (nextState: boolean) => void;
  /** Callback directo al hacer clic en el botón */
  onClick?: () => void;
  /** Deshabilita la interacción con el botón */
  disabled?: boolean;
  /** Texto del tooltip cuando la selección múltiple está activa */
  activeTooltip?: string;
  /** Texto del tooltip cuando la selección múltiple está inactiva */
  inactiveTooltip?: string;
  /** Clases CSS adicionales */
  className?: string;
  /** Tamaño del botón de ícono */
  size?: 'xs' | 'sm' | 'md';
}

/**
 * Botón con toggle estandarizado para activar o desactivar la selección múltiple
 * en tablas, DataGrid y vistas SplitLayout.
 */
export function MultiSelectToggleButton({
  active,
  onToggle,
  onClick,
  disabled = false,
  activeTooltip = 'Desactivar selección múltiple',
  inactiveTooltip = 'Activar selección múltiple',
  className = '',
  size = 'xs',
}: MultiSelectToggleButtonProps) {
  const tooltipText = active ? activeTooltip : inactiveTooltip;

  const handleClick = () => {
    if (onClick) {
      onClick();
    } else if (onToggle) {
      onToggle(!active);
    }
  };

  return (
    <TooltipIconButton
      tooltipText={tooltipText}
      disabled={disabled}
      size={size}
      onClick={handleClick}
      className={cn(
        'transition-all duration-150',
        active
          ? 'bg-[var(--background-muted,#f1f5f9)] text-primary-color font-medium shadow-2xs'
          : 'text-secondary-color hover:text-primary-color',
        className
      )}
    >
      <ListChecks className="size-4 shrink-0" />
    </TooltipIconButton>
  );
}

/**
 * Hook de conveniencia opcional para manejar el estado de selección múltiple
 * sin escribir useState repetitivo en cada pantalla.
 */
export function useMultiSelection(initialState = false) {
  const [enabled, setEnabled] = useState(initialState);
  const toggle = useCallback(() => setEnabled((prev) => !prev), []);

  const ToggleButton = useCallback(
    ({ className, disabled }: { className?: string; disabled?: boolean }) => (
      <MultiSelectToggleButton
        active={enabled}
        onToggle={setEnabled}
        disabled={disabled}
        className={className}
      />
    ),
    [enabled]
  );

  return {
    enabled,
    setEnabled,
    toggle,
    ToggleButton,
  };
}

export default MultiSelectToggleButton;
