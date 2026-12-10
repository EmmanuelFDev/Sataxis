import type { ResponsibleOwnerField } from "./domain/types/responsibleTypes";

export const RESPONSIBLE_OWNER_FIELD_LABELS: Record<ResponsibleOwnerField, string> = {
  functionalOwnerPersonId: "Responsable funcional",
  technicalOwnerPersonId: "Responsable tecnico",
  securityOwnerPersonId: "Responsable de seguridad",
  responsiblePersonId: "Responsable de la Posición",
};
