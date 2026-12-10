import { mapTechnicalAccessItemFromWire } from '@/features/catalog/technicalAccessTypes';
import type {
  LaborRoleModelDetailDto,
  LaborRoleListItemDto,
  SaveLaborRoleModelRequest,
} from '../api/laborRoleSchemas';
import type {
  LaborRoleDetail,
  LaborRoleFormValues,
  LaborRoleListItem,
} from './laborRoleTypes';

export function mapLaborRoleListItem(dto: LaborRoleListItemDto): LaborRoleListItem {
  return {
    id: dto.id,
    code: dto.code,
    name: dto.name,
    description: dto.description ?? '',
    criticality: dto.criticality ?? 'Medium',
    status: dto.status ?? 'Active',
    deletionPending: dto.deletionPending ?? false,
    deletionTaskId: dto.deletionTaskId ?? null,
    modelChangePending: dto.modelChangePending ?? false,
    modelChangeTaskId: dto.modelChangeTaskId ?? null,
    governedOperations: dto.governedOperations ?? [],
    pendingOperations: dto.pendingOperations ?? dto.governedOperations ?? [],
    isDeleted: dto.isDeleted ?? false,
    createdAt: dto.createdAt ?? null,
    updatedAt: dto.updatedAt ?? null,
  };
}

export function mapLaborRoleDetail(dto: LaborRoleModelDetailDto): LaborRoleDetail {
  return {
    id: dto.id,
    code: dto.code,
    name: dto.name,
    description: dto.description ?? '',
    criticality: dto.criticality ?? 'Medium',
    status: dto.status ?? 'Active',
    rowVersion: dto.rowVersion,
    technicalRoles: (dto.technicalRoles ?? []).map(mapTechnicalAccessItemFromWire),
    technicalPermissions: (dto.technicalPermissions ?? []).map(mapTechnicalAccessItemFromWire),
    deletionPending: dto.deletionPending ?? false,
    deletionTaskId: dto.deletionTaskId ?? null,
    modelChangePending: dto.modelChangePending ?? false,
    modelChangeTaskId: dto.modelChangeTaskId ?? null,
    governedOperations: dto.governedOperations ?? [],
    pendingOperations: dto.pendingOperations ?? dto.governedOperations ?? [],
    technicalRoleRemovalPendingIds: dto.technicalRoleRemovalPendingIds ?? [],
    governedTask: dto.governedTask,
    technicalPermissionRemovalPendingIds: dto.technicalPermissionRemovalPendingIds ?? [],
  };
}

export function mapLaborRoleToFormValues(detail: LaborRoleDetail): LaborRoleFormValues {
  return {
    code: detail.code,
    name: detail.name,
    description: detail.description,
    criticality: detail.criticality,
    status: detail.status,
    technicalRoleIds: detail.technicalRoles.map((r) => r.id),
    technicalPermissionIds: detail.technicalPermissions.map((p) => p.id),
    reason: '',
  };
}

export function mapFormValuesToSaveRequest(
  values: LaborRoleFormValues,
  rowVersion?: string | null,
): SaveLaborRoleModelRequest {
  return {
    code: values.code.trim(),
    name: values.name.trim(),
    description: values.description.trim() || null,
    criticality: values.criticality || 'Medium',
    status: values.status || 'Active',
    technicalRoleIds: values.technicalRoleIds,
    technicalPermissionIds: values.technicalPermissionIds,
    rowVersion: rowVersion ?? null,
    reason: values.reason.trim() || null,
  };
}
