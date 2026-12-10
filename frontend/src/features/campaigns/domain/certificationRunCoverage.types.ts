export interface CertificationRunCoverageRow {
  id: string;
  label: string;
  people: number;
  completelyEvaluatedPeople: number;
  coverageIncompletePeople: number;
  applicableAccesses: number;
  evaluatedAccesses: number;
  compliantAccesses: number;
  notEvaluableAccesses: number;
  accessFindings: number;
  accountFindings: number;
  hasIncompleteEvidence: boolean;
}

export interface CertificationRunCoverage {
  platforms: CertificationRunCoverageRow[];
  organizationUnits: CertificationRunCoverageRow[];
}
