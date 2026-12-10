import type { PersonOrganizationalAssignment } from '../api/personOrganizationRepository';

type DateFormatter = (value: unknown) => string;

export interface OrganizationalAssignmentSubtitleOptions {
  assignment: PersonOrganizationalAssignment;
  assignments: PersonOrganizationalAssignment[];
  formatDateTime: DateFormatter;
}

function parseDate(value: unknown): number | null {
  if (!value) return null;
  const timestamp = Date.parse(String(value));
  return Number.isNaN(timestamp) ? null : timestamp;
}

function hasSameOrganizationalPosition(
  left: PersonOrganizationalAssignment,
  right: PersonOrganizationalAssignment,
) {
  return String(left.organizationUnitPositionId) === String(right.organizationUnitPositionId);
}

/**
 * Returns the version of the same organizational assignment that immediately
 * precedes the target version in time. This includes scheduled versions so a
 * chain of future changes is described against its real predecessor instead
 * of always being compared with the currently active version.
 */
export function findPreviousOrganizationalAssignmentVersion(
  target: PersonOrganizationalAssignment,
  assignments: PersonOrganizationalAssignment[],
): PersonOrganizationalAssignment | undefined {
  const targetStart = parseDate(target.validFrom);
  if (targetStart === null) return undefined;

  return assignments
    .filter((candidate) => {
      if (String(candidate.id) === String(target.id)) return false;
      if (!hasSameOrganizationalPosition(candidate, target)) return false;

      const candidateStart = parseDate(candidate.validFrom);
      return candidateStart !== null && candidateStart < targetStart
        && parseDate(candidate.validTo) === targetStart;
    })
    .sort((left, right) => (parseDate(right.validFrom) ?? 0) - (parseDate(left.validFrom) ?? 0))[0];
}

export function formatOrganizationalAssignmentSubtitle({
  assignment,
  assignments,
  formatDateTime,
}: OrganizationalAssignmentSubtitleOptions): string {
  const validFromLabel = assignment.validFrom
    ? formatDateTime(assignment.validFrom)
    : 'fecha no informada';
  const validToLabel = assignment.validTo
    ? formatDateTime(assignment.validTo)
    : null;
  const assignmentKind = assignment.isPrimary ? 'principal' : 'secundaria';

  if (assignment.isHistorical) {
    return validToLabel
      ? `Vigente desde ${validFromLabel} hasta ${validToLabel}`
      : `Vigente desde ${validFromLabel}`;
  }

  if (assignment.normalizedStatus === 'Scheduled') {
    const previousVersion = findPreviousOrganizationalAssignmentVersion(assignment, assignments);

    if (!previousVersion) {
      return validToLabel
        ? `Comenzará como ${assignmentKind} el ${validFromLabel} y finalizará el ${validToLabel}`
        : `Comenzará como ${assignmentKind} el ${validFromLabel}`;
    }

    if (previousVersion.isPrimary !== assignment.isPrimary) {
      if (assignment.isPrimary) {
        return validToLabel
          ? `Pasará a ser principal el ${validFromLabel} y lo será hasta el ${validToLabel}`
          : `Pasará a ser principal el ${validFromLabel}`;
      }

      return validToLabel
        ? `Dejará de ser principal el ${validFromLabel} y continuará como secundaria hasta el ${validToLabel}`
        : `Dejará de ser principal el ${validFromLabel}`;
    }

    return validToLabel
      ? `Continuará como ${assignmentKind} desde el ${validFromLabel} hasta el ${validToLabel}`
      : `Continuará como ${assignmentKind} desde el ${validFromLabel}`;
  }

  return validToLabel
    ? `Vigente como ${assignmentKind} desde ${validFromLabel} hasta ${validToLabel}`
    : `Vigente como ${assignmentKind} desde ${validFromLabel}`;
}
