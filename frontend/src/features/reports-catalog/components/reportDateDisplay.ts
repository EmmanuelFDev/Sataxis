export interface ReportDateDisplayParts {
  datePart: string;
  timePart?: string;
}

const CANONICAL_REPORT_DATE = /^(\d{4}-\d{2}-\d{2})(?:\s+(.+))?$/;

export function reportDateDisplayParts(value: string): ReportDateDisplayParts {
  const match = CANONICAL_REPORT_DATE.exec(value.trim());
  if (!match) return { datePart: value };

  return {
    datePart: match[1],
    timePart: match[2] || undefined,
  };
}
