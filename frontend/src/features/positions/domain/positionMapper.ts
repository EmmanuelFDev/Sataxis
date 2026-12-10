import type {
  PositionDetailDto,
  PositionListItemDto,
  SavePositionRequest,
} from '../api/positionSchemas';
import type {
  PositionDetail,
  PositionFormValues,
  PositionListItem,
} from './types/positionTypes';

export const EMPTY_POSITION_FORM: PositionFormValues = {
  code: '',
  name: '',
  description: '',
  criticality: 'Medium',
  status: 'Active',
  laborRoleIds: [],
  reason: '',
};

export function mapPositionListItem(dto: PositionListItemDto): PositionListItem {
  return {
    id: dto.id,
    code: dto.code,
    name: dto.name,
    description: dto.description,
    criticality: dto.criticality,
    responsiblePersonId: dto.responsiblePersonId,
    responsiblePersonName: dto.responsiblePersonName,
    status: dto.status,
    deletionPending: dto.deletionPending,
    deletionTaskId: dto.deletionTaskId,
    modelChangePending: dto.modelChangePending,
    modelChangeTaskId: dto.modelChangeTaskId,
    governedOperations: dto.governedOperations,
    pendingOperations: dto.pendingOperations ?? dto.governedOperations ?? [],
    isDeleted: dto.isDeleted,
  };
}

export function mapPositionDetail(dto: PositionDetailDto): PositionDetail {
  return {
    id: dto.id,
    code: dto.code,
    name: dto.name,
    description: dto.description,
    criticality: dto.criticality,
    responsiblePersonId: dto.responsiblePersonId,
    responsiblePersonName: dto.responsiblePersonName,
    status: dto.status,
    deletionPending: false,
    deletionTaskId: null,
    modelChangePending: dto.pendingChanges > 0,
    modelChangeTaskId: dto.reconciliationTaskId,
    governedOperations: dto.governedOperations,
    pendingOperations: dto.pendingOperations ?? dto.governedOperations ?? [],
    rowVersion: dto.rowVersion,
    laborRoles: dto.laborRoles.map((role) => ({
      id: role.id,
      relationId: role.relationId,
      code: role.code,
      name: role.name,
      secondary: role.secondary,
      description: role.description,
      status: role.status,
      kind: role.kind,
      deletionPending: role.deletionPending,
      deletionTaskId: role.deletionTaskId,
      governedOperations: role.governedOperations,
    })),
    impactedPeople: dto.impactedPeople,
    pendingChanges: dto.pendingChanges,
    governedTask: dto.governedTask,
    relationshipGovernedOperations: dto.relationshipGovernedOperations,
    reconciliationTaskId: dto.reconciliationTaskId,
  };
}

export function mapPositionToForm(item: PositionDetail): PositionFormValues {
  return {
    code: item.code,
    name: item.name,
    description: item.description,
    criticality: item.criticality,
    responsiblePersonId: item.responsiblePersonId,
    responsiblePersonName: item.responsiblePersonName,
    status: item.status,
    laborRoleIds: item.laborRoles.map((role) => role.id),
    reason: '',
  };
}

export function mapFormToSaveRequest(
  form: PositionFormValues,
  rowVersion: string | null = null,
): SavePositionRequest {
  return {
    code: form.code.trim(),
    name: form.name.trim(),
    description: form.description.trim() ? form.description.trim() : null,
    criticality: form.criticality || 'Medium',
    responsiblePersonId: form.responsiblePersonId ?? null,
    status: form.status || 'Active',
    laborRoleIds: form.laborRoleIds,
    rowVersion: rowVersion || null,
    operationReason: form.reason.trim() ? form.reason.trim() : null,
  };
}
