import { useRef, useState } from "react";
import { PopoverModal } from "@/shared/ui/ItemListSelector/PopoverModal";
import { sataxisConfirm } from "@/features/dialogs/SataxisDialogs";
import { TechnicalAccessListBody } from "./TechnicalAccessListBody";
import type {
  TechnicalAccessItem,
  TechnicalAccessKind,
} from "./technicalAccessTypes";
import type { EntityId } from "@/shared/entityId";

interface Props {
  kind: TechnicalAccessKind;
  selected: TechnicalAccessItem[];
  fixedApplicationId?: EntityId | null;
  fixedConnectorId?: EntityId | null;
  excludedId?: EntityId | null;
  onApply: (items: TechnicalAccessItem[]) => void;
  onClose: () => void;
}

export function TechnicalAccessPicker({
  kind,
  selected,
  onApply,
  onClose,
  ...scope
}: Props) {
  const [selection, setSelection] = useState(selected);
  const accepted = useRef(false);
  const closing = useRef(false);
  async function close() {
    if (closing.current) return;
    closing.current = true;
    try {
      const changed =
        selection.length !== selected.length ||
        selection.some(
          (item) => !selected.some((original) => original.id === item.id),
        );
      if (
        !accepted.current &&
        changed &&
        !(await sataxisConfirm(
          "Tiene cambios en la selección. ¿Quiere descartarlos?",
          {
            title: "Descartar selección",
            confirmLabel: "Descartar",
            cancelLabel: "Seguir seleccionando",
          },
        ))
      )
        return;
      onClose();
    } finally {
      closing.current = false;
    }
  }
  return (
    <PopoverModal
      isOpen
      onOpenChange={(open) => {
        if (!open) void close();
      }}
      title={
        kind === "technicalroles"
          ? "Seleccionar Roles Técnicos"
          : "Seleccionar Permisos Técnicos"
      }
      subtitle="Buscá por nombre o código. La selección se conserva al cambiar de página."
      maxWidthClass="max-w-5xl"
      confirmLabel="Aplicar selección"
      onConfirm={() => {
        accepted.current = true;
        onApply(selection);
      }}
    >
      <TechnicalAccessListBody
        kind={kind}
        selected={selection}
        onChange={setSelection}
        {...scope}
      />
    </PopoverModal>
  );
}
