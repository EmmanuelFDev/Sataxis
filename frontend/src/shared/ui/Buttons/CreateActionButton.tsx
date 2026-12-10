import { Plus } from 'lucide-react';
import { TooltipIconButton } from '@/components/TooltipIconButton';

export interface CreateActionConfig {
  /** Texto visible de la acción. @default 'Crear' */
  label?: string;
  /** Texto accesible y del tooltip. Por defecto reutiliza `label`. */
  tooltip?: string;
  /** Conserva la acción visible cuando una regla externa la bloquea. */
  disabled?: boolean;
}

export interface CreateActionButtonProps extends CreateActionConfig {
  onClick: () => void;
}

/** Acción de alta reutilizable para encabezados, independiente del layout consumidor. */
export function CreateActionButton({
  label = 'Crear',
  tooltip = label,
  disabled = false,
  onClick,
}: CreateActionButtonProps) {
  return (
    <TooltipIconButton
      tooltipText={tooltip}
      disabled={disabled}
      onClick={onClick}
      className="gap-1 !px-2 text-sm font-medium text-secondary-color"
    >
      <div className="squircle-icon w-5 h-5 bg-muted text-muted-foreground flex items-center justify-center">
        <Plus className="size-3 shrink-0" />
      </div>
      <span className="hidden lg:inline">{label}</span>
    </TooltipIconButton>
  );
}
