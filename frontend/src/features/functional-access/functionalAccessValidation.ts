import { z } from 'zod';
import type { FunctionalAccessFormValues } from './functionalAccessFormValues';
import type { TechnicalAccessEntityKind } from './functionalAccessTypes';

export function functionalAccessSchema(kind: TechnicalAccessEntityKind) {
  return z.custom<FunctionalAccessFormValues>().superRefine((data, context) => {
    const draft = kind === 'technicalRole' ? data.technicalRoleDraft : data.technicalPermissionDraft;
    const required = (field: string, value: unknown, label: string) => {
      if (typeof value === 'string' ? !value.trim() : !value)
        context.addIssue({
          code: z.ZodIssueCode.custom,
          path: [field],
          message: `${label} es ${label.startsWith('La ') ? 'obligatoria' : 'obligatorio'}.`,
        });
    };
    required('code', draft.code, 'El código');
    required('name', draft.name, 'El nombre');
    if (draft.name.trim().length > 180)
      context.addIssue({ code: z.ZodIssueCode.custom, path: ['name'], message: 'El nombre admite hasta 180 caracteres.' });
    if (draft.status !== 'Active' && draft.status !== 'Inactive')
      context.addIssue({
        code: z.ZodIssueCode.custom,
        path: ['status'],
        message: 'Seleccione Activo o Inactivo para solicitar el alta o guardar el cambio.',
      });
    const physical =
      kind === 'technicalPermission' || data.technicalRoleDraft.materializationMode === 'PlatformEntitlement';
    if (physical) {
      required('businessApplicationId', draft.businessApplicationId, 'La Aplicación');
      required('connectorId', draft.connectorId, 'El Conector');
    }
    if (physical) required('action', draft.action, 'El tipo de acceso');
    if (physical && draft.connectorId) required('externalReference', draft.resource.externalReference, 'La referencia externa');
  });
}
