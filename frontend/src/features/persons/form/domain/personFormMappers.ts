import type { Person } from '../../domain/types/personTypes';
import { canonicalPersonStatus } from './personPresentation';
import type {
  CreateIntegralPersonRequest,
  PersonFormValues,
  UpdatePersonRequest,
} from './personFormTypes';

export const EMPTY_PERSON_FORM: PersonFormValues = {
  employeeNumber: '',
  firstName: '',
  lastName: '',
  displayName: '',
  email: '',
  documentNumber: '',
  employmentType: 'Employee',
  employmentStatus: 'Active',
  terminationDate: '',
  notes: '',
  source: 'Manual SATAxis',
  costCenterId: '',
  operationReason: '',
  organizationalAssignments: [],
  laborRoleIds: [],
  agileRoleAssignments: [],
};

export function mapPersonToFormValues(person?: Partial<Person> | null): PersonFormValues {
  if (!person) return { ...EMPTY_PERSON_FORM };

  return {
    employeeNumber: person.employeeNumber ?? '',
    firstName: person.firstName ?? '',
    lastName: person.lastName ?? '',
    displayName: person.visibleName ?? person.fullName ?? '',
    email: person.email ?? '',
    documentNumber: person.documentNumber ?? '',
    employmentType: person.employmentType ?? 'Employee',
    employmentStatus: person.employmentStatus ?? '',
    terminationDate: person.terminationDate ?? '',
    notes: person.notes ?? '',
    source: 'Manual SATAxis',
    costCenterId: person.costCenterId ? String(person.costCenterId) : '',
    operationReason: '',
    organizationalAssignments: [],
    laborRoleIds: [],
    agileRoleAssignments: [],
  };
}

export function mapFormValuesToCreateRequest(
  values: PersonFormValues,
): CreateIntegralPersonRequest {
  const displayName =
    values.displayName.trim() ||
    [values.firstName, values.lastName].filter(Boolean).join(' ').trim();

  const validFrom = new Date().toISOString();

  const organizationalAssignments = values.organizationalAssignments.map((draft) => ({
    organizationUnitPositionId: draft.organizationUnitPositionId,
    exclusions: draft.exclusions,
    isPrimary: draft.isPrimary,
    validFrom: draft.validFrom ?? validFrom,
    validTo: draft.validTo ?? null,
  }));

  const agileRoleAssignments = values.agileRoleAssignments.map((draft) => ({
    structureType: draft.structureType,
    structureId: draft.structureId,
    agileRoleId: draft.agileRoleId,
    exclusions: draft.exclusions,
    validFrom: draft.validFrom || null,
    validTo: draft.validTo || null,
    isPrimary: false,
    reason: null,
  }));

  return {
    operationReason: values.operationReason.trim() || null,
    person: {
      employeeNumber: values.employeeNumber.trim(),
      firstName: values.firstName.trim(),
      lastName: values.lastName.trim(),
      displayName,
      name: displayName,
      email: values.email.trim(),
      documentNumber: values.documentNumber.trim() || null,
      employmentType: 'Employee',
      employmentStatus: values.employmentStatus,
      status: values.employmentStatus,
      notes: values.notes.trim() || null,
      source: values.source.trim() || 'Manual SATAxis',
      companyId: null,
      costCenterId: values.costCenterId ? values.costCenterId : null,
    },
    organizationalAssignments,
    laborRoleIds: values.laborRoleIds,
    agileRoleAssignments,
  };
}

export function mapFormValuesToUpdateRequest(values: PersonFormValues): UpdatePersonRequest {
  const displayName =
    values.displayName.trim() ||
    [values.firstName, values.lastName].filter(Boolean).join(' ').trim();

  return {
    operationReason: values.operationReason.trim() || null,
    employeeNumber: values.employeeNumber.trim(),
    firstName: values.firstName.trim(),
    lastName: values.lastName.trim(),
    displayName,
    email: values.email.trim(),
    documentNumber: values.documentNumber.trim() || null,
    employmentType: values.employmentType || 'Employee',
    employmentStatus: values.employmentStatus,
    ...(canonicalPersonStatus(values.employmentStatus) === 'Terminated'
      ? { terminationDate: values.terminationDate || null } : {}),
    notes: values.notes.trim() || null,
    source: values.source.trim() || undefined,
    costCenterId: values.costCenterId ? values.costCenterId : null,
  };
}
