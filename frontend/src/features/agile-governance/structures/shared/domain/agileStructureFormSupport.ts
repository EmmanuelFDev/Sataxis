import { z } from 'zod';
import { isExactInstant } from '@/services/exactSystemTime';
import type { AgileEntityReference, AgileValidityFormValues } from '../../../shared/domain/agileCommon.types';

export const agileStatusSchema = z.enum(['Activo', 'Inactivo']);
export const entityIdSchema = z.string().uuid('Seleccione una referencia válida.');
export const optionalEntityIdSchema = entityIdSchema.nullable();
export const reasonSchema = z.string().trim()
  .max(4000, 'El motivo no puede superar los 4000 caracteres.');

export const agileEntityReferenceSchema: z.ZodType<AgileEntityReference> = z.object({
  id: entityIdSchema,
  code: z.string(),
  name: z.string(),
});

export const agileValiditySchema: z.ZodType<AgileValidityFormValues> = z.object({
  mode: z.enum(['Permanente', 'Temporal']),
  validFrom: z.string(),
  validTo: z.string(),
}).superRefine((validity, context) => {
  for (const field of ['validFrom', 'validTo'] as const) {
    if (field === 'validTo' && validity.mode === 'Permanente') continue;
    if ((validity[field] && !isExactInstant(validity[field])) || (validity.mode === 'Temporal' && !validity[field])) {
      context.addIssue({ code: z.ZodIssueCode.custom, path: [field], message: 'Seleccione fecha, hora y zona válidas.' });
    }
  }
  if (validity.mode === 'Temporal' && isExactInstant(validity.validFrom) && isExactInstant(validity.validTo)
      && Date.parse(validity.validTo) <= Date.parse(validity.validFrom)) {
    context.addIssue({ code: z.ZodIssueCode.custom, path: ['validTo'], message: 'El fin debe ser posterior al inicio.' });
  }
});

export function validityFromDates(
  validFrom: string | null,
  validTo: string | null,
): AgileValidityFormValues {
  return {
    mode: validTo ? 'Temporal' : 'Permanente',
    validFrom: validFrom ?? '',
    validTo: validTo ?? '',
  };
}

export function validityToDates(validity: AgileValidityFormValues) {
  return {
    validFrom: validity.validFrom || null,
    validTo: validity.mode === 'Temporal' ? validity.validTo || null : null,
  };
}

export function personLookup(
  id: string,
  name: string,
): AgileEntityReference {
  return { id, code: '', name };
}

export function organizationUnitLookup(
  id: string,
  name: string,
): AgileEntityReference {
  return { id, code: '', name };
}
