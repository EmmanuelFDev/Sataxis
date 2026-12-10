import { z } from 'zod';
import type { EntityId } from '@/shared/entityId';
import type { SysRoleFormState } from './api/sysRolesRepository';

const permissionSchema = z.object({
  menuKey: z.string().min(1),
  view: z.boolean(),
  create: z.boolean(),
  edit: z.boolean(),
  delete: z.boolean(),
});

export const sysRoleFormSchema: z.ZodType<SysRoleFormState> = z.object({
  code: z.string().trim().min(1, 'El código es obligatorio.').max(128, 'El código admite hasta 128 caracteres.'),
  name: z.string().trim().min(1, 'El nombre es obligatorio.').max(256, 'El nombre admite hasta 256 caracteres.'),
  description: z.string(),
  isActive: z.boolean(),
  permissions: z.array(permissionSchema),
  resourcePermissionKeys: z.array(z.string().min(1)),
  sysUserIds: z.array(z.custom<EntityId>(value => typeof value === 'string' && value.length > 0)),
  sysGroupIds: z.array(z.custom<EntityId>(value => typeof value === 'string' && value.length > 0)),
  operationReason: z.string().max(4000, 'El motivo admite hasta 4000 caracteres.'),
});
