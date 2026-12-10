import { useCallback, useState } from 'react';
import { isExactInstant } from '@/services/exactSystemTime';
import type { OrganizationUnitOptionItem } from '@/features/organization-units';
import type { PositionOptionItem } from '@/features/positions';
import {
  validateNewPrimaryAssignment,
  type PrimaryAssignmentCandidate,
} from '@/features/persons/domain/personOrganizationalAssignmentValidation';

export interface PersonAssignPositionFormValues {
  organizationUnit: OrganizationUnitOptionItem | null;
  position: PositionOptionItem | null;
  validFrom: string;
  hasEnd: boolean;
  validTo: string;
  isPrimary: boolean;
  assignedPositionIdsForSelectedUnit: string[];
  existingAssignments: PrimaryAssignmentCandidate[];
}

export interface PersonAssignPositionValidationErrors {
  organizationUnit?: string;
  position?: string;
  validFrom?: string;
  validTo?: string;
  primary?: string;
}

export function validatePersonAssignPosition(
  values: PersonAssignPositionFormValues
): PersonAssignPositionValidationErrors {
  const errors: PersonAssignPositionValidationErrors = {};

  // 1. Unidad organizativa
  if (!values.organizationUnit || !values.organizationUnit.id) {
    errors.organizationUnit = 'Seleccione una unidad organizativa.';
  }

  // 2. Puesto
  if (!values.position || !values.position.id) {
    errors.position = 'Seleccione un puesto.';
  } else if (values.assignedPositionIdsForSelectedUnit.includes(String(values.position.id))) {
    errors.position = 'La posición seleccionada ya está asignada para esta unidad organizativa en ese período.';
  }

  // 3. Fecha y hora de inicio
  const isStartValid = Boolean(values.validFrom && isExactInstant(values.validFrom));
  if (!isStartValid) {
    errors.validFrom = 'Seleccione una fecha y hora de inicio válida.';
  }

  // 4. Fecha y hora de finalización
  if (values.hasEnd) {
    const isEndValid = Boolean(values.validTo && isExactInstant(values.validTo));
    if (!isEndValid) {
      errors.validTo = 'Seleccione una fecha y hora de finalización válida.';
    } else if (isStartValid) {
      const startTime = Date.parse(values.validFrom);
      const endTime = Date.parse(values.validTo);
      if (Number.isFinite(startTime) && Number.isFinite(endTime) && endTime <= startTime) {
        errors.validTo = 'La fecha y hora de finalización debe ser posterior a la de inicio.';
      }
    }
  }

  // 5. Asignación principal
  if (values.isPrimary && isStartValid) {
    const effectiveEnd = values.hasEnd && isExactInstant(values.validTo) ? values.validTo : null;
    const primaryError = validateNewPrimaryAssignment(
      values.existingAssignments,
      true,
      values.validFrom,
      effectiveEnd
    );
    if (primaryError) {
      errors.primary = primaryError;
    }
  }

  return errors;
}

export function usePersonAssignPositionValidation() {
  const [fieldErrors, setFieldErrors] = useState<PersonAssignPositionValidationErrors>({});

  const validate = useCallback((values: PersonAssignPositionFormValues): boolean => {
    const errors = validatePersonAssignPosition(values);
    setFieldErrors(errors);
    return Object.keys(errors).length === 0;
  }, []);

  const clearFieldError = useCallback((field: keyof PersonAssignPositionValidationErrors) => {
    setFieldErrors((prev) => {
      if (!prev[field]) return prev;
      const next = { ...prev };
      delete next[field];
      return next;
    });
  }, []);

  const clearErrors = useCallback(() => {
    setFieldErrors({});
  }, []);

  const setFieldError = useCallback(
    (field: keyof PersonAssignPositionValidationErrors, error: string) => {
      setFieldErrors((prev) => ({ ...prev, [field]: error }));
    },
    []
  );

  return {
    fieldErrors,
    validate,
    clearFieldError,
    clearErrors,
    setFieldError,
  };
}
