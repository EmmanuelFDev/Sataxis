import type { EntityId } from "@/shared/entityId";

export type PositionLaborRolePageMode = "blank" | "view" | "create";

export interface PositionLaborRoleLookupItem {
  id: EntityId;
  code: string;
  name: string;
  secondary?: string;
  description?: string;
  status?: string;
  kind?: string;
  deletionPending?: boolean;
  deletionTaskId?: string | null;
}

export interface PositionLaborRoleListItem {
  id: EntityId;
  code: string;
  name: string;
  description: string;
  criticality: string;
  status: string;
  deletedAt?: string | null;
  deletionPending: boolean;
  deletionTaskId?: string | null;
}

export interface PositionLaborRoleDraft {
  code: string;
  name: string;
  description: string;
  criticality: string;
  status: string;
  reason: string;
}

export interface PositionLaborRoleModel {
  id: EntityId;
  code: string;
  name: string;
  description: string;
  criticality: string;
  status: string;
  rowVersion: string;
  laborRoles: PositionLaborRoleLookupItem[];
  impactedPeople: number;
  pendingChanges: number;
  reconciliationTaskId?: EntityId | null;
}

export interface PositionLaborRoleSavePayload {
  code: string;
  name: string;
  description: string;
  criticality: string;
  status: string;
  laborRoleIds: EntityId[];
  rowVersion: string | null;
  operationReason: string | null;
}

export interface PositionLaborRolePageResult {
  items: PositionLaborRoleListItem[];
  total: number;
  page: number;
  pageSize: number;
}
