import type { EntityId } from "@/shared/entityId";

export type AgileExpirationSourceType =
  | "AgileTribe"
  | "AgileSquad"
  | "AgileRole"
  | "AgileStructureRoleConfiguration"
  | "PersonAgileRoleAssignment";

export type AgileExpirationPolicy = {
  sourceType: AgileExpirationSourceType;
  sourceId: EntityId | null;
  sourceName?: string | null;
  policy: string;
  noticeDays: number;
  graceDays: number;
  isOverride: boolean;
  rowVersion: string;
  createdAt?: string | null;
  updatedAt?: string | null;
};

export type AgileExpirationSourceOption = {
  id: EntityId;
  name: string;
  detail: string;
  status: string;
};

export const agileExpirationSourceLabels: Record<AgileExpirationSourceType, string> = {
  AgileTribe: "Tribe",
  AgileSquad: "Squad",
  AgileRole: "Rol Agile",
  AgileStructureRoleConfiguration: "Configuración del Rol Agile en la estructura",
  PersonAgileRoleAssignment: "Asignación de Identidad",
};

export const agileExpirationPolicyLabels: Record<string, string> = {
  Automatic: "Automático",
  ReviewBeforeExpiration: "Revisión previa y vencimiento automático",
  AutomaticWithAcknowledgement: "Automático con acuse posterior",
};
