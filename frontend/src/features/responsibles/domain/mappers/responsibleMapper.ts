import type { EntityId } from '@/shared/entityId';
import type {
  ResponsiblePerson,
  ResponsibleRow,
} from "../types/responsibleTypes";

export interface ResponsibleRowDto extends ResponsibleRow {}

export interface ResponsiblePersonDto {
  id?: unknown;
  personId?: unknown;
  firstName?: string | null;
  lastName?: string | null;
  email?: string | null;
  employeeNumber?: string | null;
}

export function mapResponsibleRow(dto: ResponsibleRowDto): ResponsibleRow {
  return { ...dto };
}

export function mapResponsiblePerson(dto: ResponsiblePersonDto): ResponsiblePerson {
  const rawPersonId = dto.id ?? dto.personId;
  const personId = rawPersonId && typeof rawPersonId === 'string' ? (rawPersonId as EntityId) : null;
  return {
    id: dto.id && typeof dto.id === 'string' ? (dto.id as EntityId) : undefined,
    personId,
    firstName: dto.firstName,
    lastName: dto.lastName,
    email: dto.email,
    employeeNumber: dto.employeeNumber,
  };
}
