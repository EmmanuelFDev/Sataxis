import { z } from 'zod';
import type { Person } from '../../domain/types/personTypes';
import type { PersonTabId } from './personFormTypes';
import { canonicalPersonStatus } from './personPresentation';

export const personOrganizationalAssignmentDraftSchema = z.object({
  clientId: z.string(),
  organizationUnitId: z.string(),
  positionId: z.string(),
  organizationUnitPositionId: z
    .string()
    .trim()
    .min(1, 'La asignación organizativa debe contener un puesto habilitado válido.'),
  organizationUnitName: z.string().optional(),
  organizationUnitCode: z.string().optional(),
  positionName: z.string().optional(),
  positionCode: z.string().optional(),
  isPrimary: z.boolean(),
});

export const personFormSchema = z.object({
  employeeNumber: z
    .string()
    .trim()
    .min(1, 'El legajo / ID de empleado es obligatorio.')
    .max(50, 'El legajo no puede superar los 50 caracteres.'),
  firstName: z
    .string()
    .trim()
    .min(1, 'El nombre es obligatorio.')
    .max(256, 'El nombre no puede superar los 256 caracteres.'),
  lastName: z
    .string()
    .trim()
    .min(1, 'El apellido es obligatorio.')
    .max(256, 'El apellido no puede superar los 256 caracteres.'),
  displayName: z.string(),
  email: z
    .string()
    .trim()
    .min(1, 'El correo electrónico es obligatorio.')
    .email('Debe ingresar un correo electrónico válido.')
    .max(320, 'El correo electrónico no puede superar los 320 caracteres.'),
  documentNumber: z.string(),
  employmentType: z.string().min(1, 'Debe seleccionar un tipo de vínculo laboral.').max(64, 'El vínculo laboral admite hasta 64 caracteres.'),
  employmentStatus: z.string().min(1, 'Debe seleccionar un estado laboral.').max(64, 'El estado laboral admite hasta 64 caracteres.'),
  terminationDate: z.string(),
  notes: z.string(),
  source: z.string(),
  costCenterId: z.string(),
  operationReason: z.string().max(4000, 'El motivo no puede superar los 4000 caracteres.'),
  organizationalAssignments: z.array(personOrganizationalAssignmentDraftSchema),
  laborRoleIds: z.array(z.string()),
  agileRoleAssignments: z.array(z.any()),
});

export function personUpdateFormSchema(original: Pick<Person, 'employmentStatus' | 'terminationDate'> | null | undefined) {
  return personFormSchema.extend({ employmentStatus: z.string().max(64, 'El estado laboral admite hasta 64 caracteres.') }).superRefine((values, ctx) => {
    if (canonicalPersonStatus(values.employmentStatus) !== 'Terminated'
      || (canonicalPersonStatus(original?.employmentStatus) === 'Terminated'
        && values.terminationDate === (original?.terminationDate ?? ''))) return;

    const date = Date.parse(values.terminationDate);
    if (!Number.isFinite(date) || date > Date.now()) {
      ctx.addIssue({
        code: 'custom', path: ['terminationDate'],
        message: Number.isFinite(date)
          ? 'La fecha de baja debe ser hoy o una fecha anterior.'
          : 'Indique la fecha de baja de la Identidad.',
      });
    }
  });
}

export const PERSON_ERROR_FIELDS_BY_TAB: Record<PersonTabId, string[]> = {
  data: [
    'employeeNumber',
    'firstName',
    'lastName',
    'displayName',
    'email',
    'documentNumber',
    'employmentType',
    'employmentStatus',
    'terminationDate',
    'notes',
    'source',
    'costCenterId',
  ],
  organization: ['organizationalAssignments', 'laborRoleIds'],
  agile: ['agileRoleAssignments'],
  accounts: [],
  access: [],
};
