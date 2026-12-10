export const PRIMARY_ASSIGNMENT_CONFLICT_MESSAGE =
  'Ya existe una asignación principal vigente.';

export interface PrimaryAssignmentCandidate {
  isPrimary?: boolean;
  isHistorical?: boolean;
  validFrom?: string;
  validTo?: string | null;
}

export function validateNewPrimaryAssignment(
  assignments: readonly PrimaryAssignmentCandidate[],
  requestedAsPrimary: boolean,
  validFrom?: string,
  validTo?: string | null,
): string | undefined {
  if (!requestedAsPrimary) return undefined;

  const hasExistingPrimary = assignments.some(
    (assignment) => assignment.isPrimary === true && assignment.isHistorical !== true
      && (!validFrom || !assignment.validTo || Date.parse(assignment.validTo) > Date.parse(validFrom))
      && (!validTo || !assignment.validFrom || Date.parse(assignment.validFrom) < Date.parse(validTo)),
  );

  return hasExistingPrimary ? PRIMARY_ASSIGNMENT_CONFLICT_MESSAGE : undefined;
}
