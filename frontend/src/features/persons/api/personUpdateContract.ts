import { buildPartialUpdate } from '@/shared/api/partialUpdate';
import type { Person } from '../domain/types/personTypes';

export type PersonEditableValues = Pick<Person,
  'employeeNumber' | 'firstName' | 'lastName' | 'email' | 'documentNumber'
  | 'employmentType' | 'employmentStatus' | 'hireDate' | 'terminationDate'
  | 'companyId' | 'costCenterId'> & { notes: string | null };

type OptionalRelationIds = 'companyId' | 'costCenterId';

export type PersonEditBaseline = Omit<PersonEditableValues, OptionalRelationIds>
  & Partial<Pick<PersonEditableValues, OptionalRelationIds>> & Pick<Person, 'rowVersion'>;

// Contrato editable explícito: nunca reenviar identificadores, auditoría o datos calculados.
export function personEditableValues(person: PersonEditableValues): PersonEditableValues {
  return {
    employeeNumber: person.employeeNumber,
    firstName: person.firstName,
    lastName: person.lastName,
    email: person.email,
    documentNumber: person.documentNumber,
    employmentType: person.employmentType,
    employmentStatus: person.employmentStatus,
    hireDate: person.hireDate,
    terminationDate: person.terminationDate,
    companyId: person.companyId,
    costCenterId: person.costCenterId,
    notes: person.notes,
  };
}

export function personPartialUpdate(original: PersonEditBaseline, edited: Partial<PersonEditableValues>, operationReason?: string | null) {
  // La lectura de Identidad puede omitir relaciones sin un identificador público.
  const before = personEditableValues({
    ...original,
    companyId: original.companyId ?? null,
    costCenterId: original.costCenterId ?? null,
  });
  // Ausente conserva el snapshot original; null continúa siendo un borrado explícito.
  return buildPartialUpdate(before, personEditableValues({ ...before, ...edited }), original.rowVersion, operationReason);
}
