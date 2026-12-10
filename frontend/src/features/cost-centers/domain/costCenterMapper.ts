import {
  saveCostCenterRequestSchema,
  type CostCenterDto,
} from '../api/costCenterSchemas';
import {
  costCenterFormSchema,
  type CostCenterFormState,
} from './costCenterFormSchema';
import type { CostCenter, CostCenterSavePayload } from './costCenterTypes';

export const EMPTY_COST_CENTER_FORM: CostCenterFormState = {
  code: '',
  name: '',
  companyId: null,
  status: 'Active',
  selectedPersonIds: [],
  selectedPersons: [],
  operationReason: '',
};

export function mapCostCenter(dto: CostCenterDto): CostCenter {
  return {
    id: dto.id,
    code: dto.code,
    name: dto.name,
    companyId: dto.companyId,
    status: dto.status,
    isDeleted: dto.isDeleted,
    deletionPending: dto.deletionPending,
    creationPending: dto.creationPending,
    deletionTaskId: dto.deletionTaskId,
    governedOperations: dto.governedOperations ?? [],
    pendingOperations: dto.pendingOperations ?? dto.governedOperations ?? [],
    rowVersion: dto.rowVersion,
    governedTask: dto.governedTask,
    persons: dto.persons ?? undefined,
  };
}

export function mapCostCenterToForm(item: CostCenter): CostCenterFormState {
  const persons = item.persons ?? [];
  return {
    code: item.code,
    name: item.name,
    companyId: item.companyId,
    status: item.status,
    selectedPersonIds: persons.map((person) => person.id),
    selectedPersons: persons,
    operationReason: '',
  };
}

export function mapCostCenterFormToPayload(form: CostCenterFormState): CostCenterSavePayload {
  const validated = costCenterFormSchema.parse(form);

  return saveCostCenterRequestSchema.parse({
    code: validated.code.toUpperCase(),
    name: validated.name,
    companyId: validated.companyId,
    status: validated.status,
    personIds: validated.selectedPersonIds,
    operationReason: validated.operationReason?.trim() || null,
  });
}
