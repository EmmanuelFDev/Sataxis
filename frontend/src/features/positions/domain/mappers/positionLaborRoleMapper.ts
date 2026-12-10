import type {
  PositionLaborRoleDraft,
  PositionLaborRoleListItem,
  PositionLaborRoleLookupItem,
  PositionLaborRoleModel,
  PositionLaborRoleSavePayload,
} from "../types/positionLaborRoleTypes";
export interface PositionLaborRoleListItemDto {
  id?: string;
  code?: string;
  name?: string;
  description?: string;
  criticality?: string;
  status?: string;
  deletedAt?: string | null;
  deletionPending?: boolean;
  deletionTaskId?: string | null;
}

export interface PositionLaborRoleModelDto {
  id: string;
  code: string;
  name: string;
  description: string;
  criticality: string;
  status: string;
  rowVersion: string;
  laborRoles: PositionLaborRoleLookupItem[];
  impactedPeople: number;
  pendingChanges: number;
  reconciliationTaskId?: string | null;
}


export function mapPositionLaborRoleListItem(
  dto: PositionLaborRoleListItemDto,
): PositionLaborRoleListItem {
  return {
    id: dto.id ?? "",
    code: dto.code ?? "",
    name: dto.name ?? "",
    description: dto.description ?? "",
    criticality: dto.criticality ?? "",
    status: dto.status ?? "",
    deletedAt: dto.deletedAt ?? null,
    deletionPending: dto.deletionPending ?? false,
    deletionTaskId: dto.deletionTaskId ?? null,
  };
}

export function mapPositionLaborRoleModel(
  dto: PositionLaborRoleModelDto,
): PositionLaborRoleModel {
  return {
    id: dto.id,
    code: dto.code,
    name: dto.name,
    description: dto.description,
    criticality: dto.criticality,
    status: dto.status,
    rowVersion: dto.rowVersion ?? "",
    laborRoles: dto.laborRoles ?? [],
    impactedPeople: dto.impactedPeople ?? 0,
    pendingChanges: dto.pendingChanges ?? 0,
    reconciliationTaskId: dto.reconciliationTaskId ?? null,
  };
}

export function mapPositionLaborRoleModelToDraft(
  model: PositionLaborRoleModel,
  useFallbacks: boolean,
): PositionLaborRoleDraft {
  return {
    code: model.code,
    name: model.name,
    description: model.description,
    criticality: useFallbacks ? model.criticality || "Medium" : model.criticality,
    status: useFallbacks ? model.status || "Active" : model.status,
    reason: '',
  };
}

export function mapPositionLaborRoleDraftToPayload(
  draft: PositionLaborRoleDraft,
  laborRoles: PositionLaborRoleLookupItem[],
  rowVersion: string,
): PositionLaborRoleSavePayload {
  return {
    code: draft.code.trim(),
    name: draft.name.trim(),
    description: draft.description.trim(),
    criticality: draft.criticality,
    status: draft.status,
    laborRoleIds: laborRoles.map((item) => item.id),
    rowVersion: rowVersion || null,
    operationReason: draft.reason.trim() || null,
  };
}
