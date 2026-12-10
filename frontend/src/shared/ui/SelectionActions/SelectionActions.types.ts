import type { ReactNode } from "react";
import type { FloatingPosition } from "../FloatingContainer/FloatingContainer.types";

export type SelectionActionsMode = "idle" | "confirmation";

export type SelectionActionVariant = "default" | "primary" | "danger" | "outline" | "ghost";

export interface SelectionActionOption {
  id: string;
  label: string;
  icon?: ReactNode;
  /** Visual variant: 'primary' (default) | 'danger' | 'outline' | 'ghost' | 'default' */
  variant?: SelectionActionVariant;
  /** @deprecated Use variant="primary" */
  isPrimary?: boolean;
  /** @deprecated Use variant="danger" */
  isDanger?: boolean;
  /** If true, clicking this action transitions to the confirmation view (Keep / Discard / Retry) */
  requiresConfirmation?: boolean;
  /** Modo de confirmación: 'inline' (dentro del menú) o 'dialog' (cuadro de diálogo del sistema SATAxisDialogs) */
  confirmationMode?: 'inline' | 'dialog';
  /** Título del cuadro de diálogo si confirmationMode="dialog" */
  confirmationTitle?: string;
  /** Custom label, icon or element for confirm button (default: 'Confirmar') */
  confirmLabel?: ReactNode;
  /** Custom label, icon or element for discard/cancel button (default: 'Cancelar') */
  discardLabel?: ReactNode;
  /** Optional custom text, badge or message during confirmation */
  confirmationMessage?: ReactNode;
  /** Optional child sub-actions for hierarchical action groups */
  children?: SelectionActionOption[];
  /** Direct on click handler (fired immediately if not requiring confirmation, or when confirmed) */
  onClick?: () => void;
  /** Callback when confirmation is accepted */
  onConfirm?: () => void;
  /** Callback when confirmation is discarded */
  onDiscard?: () => void;
  /** Callback when retry is clicked in confirmation view */
  onRetry?: () => void;
  /** Cantidad máxima de elementos permitidos para ejecutar esta acción (sin límite por defecto) */
  maxSelections?: number;
  /** Cantidad mínima de elementos requeridos para ejecutar esta acción (sin límite por defecto) */
  minSelections?: number;
  /** Deshabilita explícitamente la acción */
  disabled?: boolean;
  /** Mensaje explicativo cuando la acción está deshabilitada */
  disabledTooltip?: string;
  /** Inserta una línea divisoria / separador antes de este ítem */
  separator?: boolean;
  /** @alias separator */
  hasSeparator?: boolean;
  /** Si es un ítem separador puro */
  isSeparator?: boolean;
  /** Atajo de teclado visible (estilo Linear, ej: 'Alt U', '⇧ ⌫') */
  shortcut?: string | ReactNode;
  /** Valor o descripción breve mostrado junto a la flecha de un submenú. */
  secondaryText?: ReactNode;
  /** Marca visualmente la opción como seleccionada dentro de un grupo. */
  selected?: boolean;
  /** Título de sección encima del grupo de acciones */
  sectionTitle?: string;
}

export interface SelectionActionsProps {
  /** The trigger element (e.g. text selection, button, row card) */
  trigger?: ReactNode;
  children?: ReactNode;
  /** Optional element rendered at the start of the action bar (e.g. selection counter badge) */
  leadSlot?: ReactNode;
  /** Primary visible action options */
  actions?: SelectionActionOption[];
  /** Secondary actions hidden behind the expand chevron */
  moreActions?: SelectionActionOption[];
  /** Controlled open state */
  open?: boolean;
  /** Default open state */
  defaultOpen?: boolean;
  /** On open change callback */
  onOpenChange?: (open: boolean) => void;
  /** Whether to show a minimalist transparent prompt input in the bar */
  allowPromptInput?: boolean;
  /** Placeholder for prompt input */
  promptPlaceholder?: string;
  /** Callback when a prompt is submitted */
  onSubmitPrompt?: (prompt: string) => void;
  /** Current mode: 'idle' | 'confirmation' */
  mode?: SelectionActionsMode;
  /** Callback when mode changes */
  onModeChange?: (mode: SelectionActionsMode) => void;
  /** Relative alignment when not floating: 'center' | 'start' | 'end' */
  align?: "center" | "start" | "end";
  /** Relative placement when not floating: 'bottom' | 'top' */
  placement?: "bottom" | "top";
  /** Floating position using FloatingContainer (e.g. 'bottom-center', 'bottom-right', 'top-center') */
  floatingPosition?: FloatingPosition;
  /** Floating offset in px */
  offset?: number | { x: number; y: number };
  /** Floating z-index (default: 9999) */
  zIndex?: number;
  /** Custom bar className */
  className?: string;
  /** Custom wrapper style */
  style?: React.CSSProperties;
}
