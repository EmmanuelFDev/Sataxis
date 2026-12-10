import { Check, LoaderCircle, X } from "lucide-react";
import { TooltipIconButton } from "@/components/TooltipIconButton";

export interface ConfirmCancelActionButtonsProps {
  onCancel: () => void;
  onConfirm: () => void;
  loading?: boolean;
  disabled?: boolean;
  cancelTooltip?: string;
  confirmTooltip?: string;
}

/** Dúo compacto para confirmar o cancelar una edición desde encabezados y barras de acciones. */
export function ConfirmCancelActionButtons({
  onCancel,
  onConfirm,
  loading = false,
  disabled = false,
  cancelTooltip = "Cancelar edición",
  confirmTooltip = "Guardar cambios",
}: ConfirmCancelActionButtonsProps) {
  const actionsDisabled = disabled || loading;

  return (
    <>
      <TooltipIconButton
        tooltipText={cancelTooltip}
        disabled={actionsDisabled}
        onClick={onCancel}
      >
        <X className="size-4 shrink-0" />
      </TooltipIconButton>
      <TooltipIconButton
        tooltipText={loading ? "Guardando..." : confirmTooltip}
        disabled={actionsDisabled}
        onClick={onConfirm}
      >
        {loading ? (
          <LoaderCircle className="size-4 shrink-0 animate-spin" />
        ) : (
          <Check className="size-4 shrink-0" />
        )}
      </TooltipIconButton>
    </>
  );
}

export default ConfirmCancelActionButtons;
