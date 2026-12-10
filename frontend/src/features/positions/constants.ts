import type { PositionLaborRoleDraft } from "./domain/types/positionLaborRoleTypes";

export const POSITION_LABOR_ROLE_PAGE_SIZE = 30;

export const POSITION_CRITICALITY_OPTIONS = [
  "Low",
  "Medium",
  "High",
  "Critical",
] as const;

export const POSITION_STATUS_OPTIONS = [
  "Active",
  "Inactive",
] as const;

export const POSITION_STATUS_FILTER_OPTIONS = [
  { label: "Todos", value: "all" },
  { label: "Activos", value: "Active" },
  { label: "Inactivos", value: "Inactive" },
] as const;

export function createEmptyPositionLaborRoleDraft(): PositionLaborRoleDraft {
  return {
    code: "",
    name: "",
    description: "",
    criticality: "Medium",
    status: "Active",
    reason: "",
  };
}
