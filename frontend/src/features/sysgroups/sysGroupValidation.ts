import { z } from 'zod';
import type { EntityId } from '@/shared/entityId';
import type { SysGroupFormState } from './sysGroupTypes';

const entityId = z.custom<EntityId>(value => typeof value === 'string' && value.length > 0);

export const sysGroupFormSchema: z.ZodType<SysGroupFormState> = z.object({
  code: z.string().trim().min(1, 'El código es obligatorio.').max(128, 'El código admite hasta 128 caracteres.'),
  name: z.string().trim().min(1, 'El nombre es obligatorio.').max(256, 'El nombre admite hasta 256 caracteres.'),
  description: z.string(),
  groupSource: z.enum(['Internal', 'ActiveDirectory']),
  externalAccountName: z.string().trim().max(256, 'El nombre de cuenta admite hasta 256 caracteres.'),
  isActive: z.boolean(),
  sysRoleIds: z.array(entityId),
  sysUserIds: z.array(entityId),
  operationReason: z.string().max(4000, 'El motivo admite hasta 4000 caracteres.'),
}).superRefine((value, context) => {
  if (value.groupSource === 'ActiveDirectory' && (!value.externalAccountName || /[\\/,=@]/.test(value.externalAccountName))) {
    context.addIssue({ code: z.ZodIssueCode.custom, path: ['externalAccountName'],
      message: 'Indicá el sAMAccountName del grupo, sin dominio ni Distinguished name.' });
  }
});
