import { z } from 'zod';
import type { EntityId } from '@/shared/entityId';
import type { SysUser, SysUserFormState, SystemPasswordPolicy } from './sysUserTypes';

const entityId = z.custom<EntityId>(value => typeof value === 'string' && value.length > 0);

export function sysUserFormSchema(item: SysUser | null | undefined, passwordPolicy: SystemPasswordPolicy): z.ZodType<SysUserFormState> {
  return z.object({
    username: z.string().trim().max(256, 'El usuario no puede superar los 256 caracteres.'),
    displayName: z.string().trim().min(1, 'Ingresá el nombre visible.').max(256, 'El nombre visible no puede superar los 256 caracteres.'),
    email: z.string().trim().min(1, 'Ingresá el correo electrónico.').max(320, 'El correo no puede superar los 320 caracteres.').refine(
      value => value.length === 0 || z.string().email().safeParse(value).success,
      'Ingresá un correo electrónico válido.',
    ),
    userType: z.enum(['Internal', 'ExternalAd']),
    isActive: z.boolean(),
    personId: entityId.nullable(),
    password: z.string().max(passwordPolicy.maximumLength, `La contraseña no puede superar los ${passwordPolicy.maximumLength} caracteres.`),
    passwordConfirmation: z.string().max(passwordPolicy.maximumLength, `La confirmación no puede superar los ${passwordPolicy.maximumLength} caracteres.`),
    resetPassword: z.boolean(),
    operationReason: z.string().max(4000, 'El motivo no puede superar los 4000 caracteres.'),
    sysGroupIds: z.array(entityId),
    sysRoleIds: z.array(entityId),
  }).superRefine((value, context) => {
    if (value.userType === 'ExternalAd') {
      if (!value.username || /[\\/@,=]/.test(value.username)) {
        context.addIssue({ code: z.ZodIssueCode.custom, path: ['username'], message: 'Ingresá el nombre de cuenta AD (sAMAccountName), sin dominio ni correo electrónico.' });
      }
      if (value.password || value.passwordConfirmation || value.resetPassword) {
        context.addIssue({ code: z.ZodIssueCode.custom, path: ['password'], message: 'Los usuarios de Active Directory no admiten contraseña local.' });
      }
      return;
    }

    const passwordRequired = !item
      || item.userType !== 'Internal'
      || item.authenticationSource !== 'Internal'
      || value.resetPassword;
    if (passwordRequired && !value.password) {
      context.addIssue({ code: z.ZodIssueCode.custom, path: ['password'], message: 'Definí una contraseña para el usuario interno.' });
    }
    if (value.password) {
      const requirements = [
        value.password.length < passwordPolicy.minimumLength
          ? `La contraseña debe contener al menos ${passwordPolicy.minimumLength} caracteres.` : null,
        value.password.length > passwordPolicy.maximumLength
          ? `La contraseña no puede superar ${passwordPolicy.maximumLength} caracteres.` : null,
        passwordPolicy.requiresUppercase && !/[A-Z]/.test(value.password)
          ? 'La contraseña debe incluir una letra mayúscula.' : null,
        passwordPolicy.requiresLowercase && !/[a-z]/.test(value.password)
          ? 'La contraseña debe incluir una letra minúscula.' : null,
        passwordPolicy.requiresDigit && !/\d/.test(value.password)
          ? 'La contraseña debe incluir un número.' : null,
        passwordPolicy.requiresNonAlphanumeric && !/[^\p{L}\p{N}]/u.test(value.password)
          ? 'La contraseña debe incluir un carácter especial.' : null,
      ].filter((message): message is string => Boolean(message));
      if (requirements[0]) context.addIssue({ code: z.ZodIssueCode.custom, path: ['password'], message: requirements[0] });
    }
    if (passwordRequired && value.password !== value.passwordConfirmation) {
      context.addIssue({ code: z.ZodIssueCode.custom, path: ['passwordConfirmation'], message: 'Las contraseñas no coinciden.' });
    }
  });
}
