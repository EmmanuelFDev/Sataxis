import { useCallback, useMemo, useState } from 'react';
import { z } from 'zod';
import { isExactInstant } from '@/services/exactSystemTime';
import type { OrgAssignmentModalAction } from '../components/PersonAssignmentActionModal';
import { validatePrimaryChangeEffectiveAt } from '../domain/personPrimaryChangePeriodValidation';

export interface PersonAssignmentActionFormValues {
  actionKind: OrgAssignmentModalAction;
  moveUnitId: string;
  movePositionId: string;
  targetPairId: string;
  effectiveAt: string;
  returnAt: string;
  isTemporary: boolean;
  useCurrentTime: boolean;
  reason: string;
}

export type PersonAssignmentActionField =
  | 'moveUnitId'
  | 'movePositionId'
  | 'effectiveAt'
  | 'returnAt'
  | 'reason'
  | 'form';

export type PersonAssignmentActionFieldErrors = Partial<Record<PersonAssignmentActionField, string>>;

interface PersonAssignmentActionValidationContext {
  assignmentIsPrimary: boolean;
  assignmentRowVersion?: string;
  assignmentPairId?: string;
  assignmentValidFrom?: string;
  assignmentValidTo?: string | null;
  movementCanCompensate?: boolean;
  movementRowVersion?: string;
}

function addIssue(
  context: z.RefinementCtx,
  field: PersonAssignmentActionField,
  message: string,
) {
  context.addIssue({ code: z.ZodIssueCode.custom, path: [field], message });
}

function createSchema(context: PersonAssignmentActionValidationContext) {
  return z.object({
    actionKind: z.enum(['move', 'return', 'close', 'make-primary', 'cancel']),
    moveUnitId: z.string(),
    movePositionId: z.string(),
    targetPairId: z.string(),
    effectiveAt: z.string(),
    returnAt: z.string(),
    isTemporary: z.boolean(),
    useCurrentTime: z.boolean(),
    reason: z.string()
      .trim()
      .max(4000, 'El motivo no puede superar los 4000 caracteres.'),
  }).superRefine((values, refinement) => {
    const cancellation = values.actionKind === 'cancel';
    const currentTime = (values.actionKind === 'return' || values.actionKind === 'move') && values.useCurrentTime;
    const now = Date.now();

    if (currentTime && context.assignmentValidFrom && Date.parse(context.assignmentValidFrom) >= now) {
      addIssue(refinement, 'effectiveAt', 'La asignación todavía no comenzó. Elegí una fecha posterior a su inicio.');
    }
    if (!cancellation && !currentTime) {
      if (!isExactInstant(values.effectiveAt)) {
        addIssue(refinement, 'effectiveAt', 'Seleccioná una fecha y hora válidas.');
      } else {
        const periodError = validatePrimaryChangeEffectiveAt(
          values.effectiveAt,
          context.assignmentValidFrom,
          values.actionKind === 'move' ? null : context.assignmentValidTo,
        );
        if (periodError) addIssue(refinement, 'effectiveAt', periodError);
        if ((values.actionKind === 'return' || values.actionKind === 'move') && Date.parse(values.effectiveAt) < now) {
          addIssue(
            refinement,
            'effectiveAt',
            'La fecha y hora elegidas ya pasaron. Elegí un instante futuro o Ahora.',
          );
        }
      }
    }

    if (values.actionKind === 'move') {
      if (!context.assignmentIsPrimary) {
        addIssue(refinement, 'form', 'Sólo se puede mover la Posición primaria.');
      }
      if (!context.assignmentRowVersion) {
        addIssue(refinement, 'form', 'No se pudo obtener la versión vigente de la asignación. Actualizá la pantalla e intentá nuevamente.');
      }
      if (!values.moveUnitId) {
        addIssue(refinement, 'moveUnitId', 'La Unidad Organizativa es obligatoria.');
      }
      if (!values.movePositionId) {
        addIssue(refinement, 'movePositionId', 'La nueva Posición es obligatoria.');
      } else if (!values.targetPairId) {
        addIssue(refinement, 'movePositionId', 'La Posición seleccionada no tiene una vinculación organizativa válida.');
      } else if (values.targetPairId === context.assignmentPairId) {
        addIssue(refinement, 'movePositionId', 'La Unidad/Posición de destino debe ser diferente de la actual.');
      }

      if (values.isTemporary) {
        if (!isExactInstant(values.returnAt)) {
          addIssue(refinement, 'returnAt', 'Seleccioná una fecha y hora de retorno válidas.');
        } else if (
          (currentTime || isExactInstant(values.effectiveAt))
          && Date.parse(values.returnAt) <= (currentTime ? now : Date.parse(values.effectiveAt))
        ) {
          addIssue(refinement, 'returnAt', 'La fecha de retorno debe ser posterior al inicio del movimiento.');
        }
      }
    }

    if (values.actionKind === 'return') {
      if (!context.assignmentIsPrimary) {
        addIssue(refinement, 'form', 'Sólo se puede volver desde la Posición primaria vigente.');
      }
      if (!context.movementCanCompensate || !context.movementRowVersion) {
        addIssue(refinement, 'form', 'Este movimiento ya no admite una vuelta. Actualizá la pantalla e intentá nuevamente.');
      }
    }
  });
}

function isValidationField(value: PropertyKey): value is PersonAssignmentActionField {
  return value === 'moveUnitId'
    || value === 'movePositionId'
    || value === 'effectiveAt'
    || value === 'returnAt'
    || value === 'reason'
    || value === 'form';
}

export function usePersonAssignmentActionValidation(
  context: PersonAssignmentActionValidationContext,
) {
  const schema = useMemo(
    () => createSchema(context),
    [
      context.assignmentIsPrimary,
      context.assignmentPairId,
      context.assignmentRowVersion,
      context.assignmentValidFrom,
      context.assignmentValidTo,
      context.movementCanCompensate,
      context.movementRowVersion,
    ],
  );
  const [fieldErrors, setFieldErrors] = useState<PersonAssignmentActionFieldErrors>({});

  const validate = useCallback((values: PersonAssignmentActionFormValues): boolean => {
    const result = schema.safeParse(values);
    if (result.success) {
      setFieldErrors({});
      return true;
    }

    const nextErrors: PersonAssignmentActionFieldErrors = {};
    for (const issue of result.error.errors) {
      const field = issue.path[0];
      if (isValidationField(field) && !nextErrors[field]) {
        nextErrors[field] = issue.message;
      }
    }
    setFieldErrors(nextErrors);
    return false;
  }, [schema]);

  const clearFieldError = useCallback((field: PersonAssignmentActionField) => {
    setFieldErrors(previous => {
      if (!previous[field]) return previous;
      const next = { ...previous };
      delete next[field];
      return next;
    });
  }, []);

  const setFieldError = useCallback((field: PersonAssignmentActionField, message: string) => {
    setFieldErrors(previous => ({ ...previous, [field]: message }));
  }, []);

  const clearErrors = useCallback(() => setFieldErrors({}), []);

  return { fieldErrors, validate, clearFieldError, setFieldError, clearErrors };
}
