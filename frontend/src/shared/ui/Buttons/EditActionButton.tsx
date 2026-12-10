import { Pencil } from 'lucide-react';
import { TooltipIconButton } from '@/components/TooltipIconButton';

export interface EditActionConfig {
  /** Texto visible de la acción. @default 'Editar' */
  label?: string | null;
  /** Texto accesible y del tooltip. Por defecto reutiliza `label`. */
  tooltip?: string | null;
  /** Conserva la acción visible cuando una regla externa la bloquea. */
  disabled?: boolean;
}

export interface EditActionButtonProps extends EditActionConfig {
  onClick: () => void;
}

/** Acción de edición reutilizable para encabezados y breadcrumbs, independiente del layout consumidor. */
export function EditActionButton({
  label = null,
  tooltip = "Editar",
  disabled = false,
  onClick,
}: EditActionButtonProps) {
  return (
    <TooltipIconButton
      tooltipText={tooltip ?? ""}
      disabled={disabled}
      onClick={onClick}
      className="gap-1 !px-2 text-xs font-medium text-secondary-color"
    >
      <Pencil className="size-3.5 shrink-0" />
      <span className="hidden lg:inline">{label}</span>
    </TooltipIconButton>
  );
}
