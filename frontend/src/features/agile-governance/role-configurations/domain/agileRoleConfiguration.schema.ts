import { z } from 'zod';
import type { TechnicalAccessItem } from '@/features/catalog/technicalAccessTypes';
import type { AgileRoleConfigurationFormValues } from './agileRoleConfiguration.types';
import {
  agileEntityReferenceSchema,
  agileStatusSchema,
  agileValiditySchema,
  reasonSchema,
} from '../../structures/shared/domain/agileStructureFormSupport';

const technicalAccessSchema = z.custom<TechnicalAccessItem>(
  value => Boolean(value && typeof value === 'object' && 'id' in value),
  'El acceso técnico seleccionado no es válido.',
);

export const agileRoleConfigurationFormSchema: z.ZodType<AgileRoleConfigurationFormValues> = z.object({
  structureType: z.enum(['Tribe', 'Squad', 'Chapter', 'Guild']),
  structure: agileEntityReferenceSchema.nullable().refine(Boolean, 'Seleccione una estructura.'),
  agileRole: agileEntityReferenceSchema.nullable().refine(Boolean, 'Seleccione un Rol Agile.'),
  status: agileStatusSchema,
  validity: agileValiditySchema,
  technicalRoles: z.array(technicalAccessSchema).max(500),
  technicalPermissions: z.array(technicalAccessSchema).max(1000),
  reason: reasonSchema,
});
