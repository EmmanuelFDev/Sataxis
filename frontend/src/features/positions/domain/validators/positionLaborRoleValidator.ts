import type { PositionLaborRoleDraft } from "../types/positionLaborRoleTypes";

export function getPositionLaborRoleValidationMessage(
  draft: PositionLaborRoleDraft,
) {
  if (!draft.code.trim() || !draft.name.trim()) {
    return "Código y nombre son obligatorios.";
  }

  return null;
}
