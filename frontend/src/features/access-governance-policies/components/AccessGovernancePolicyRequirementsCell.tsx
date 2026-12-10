import { CellTextStack } from '@/shared/ui/CellTextStack/CellTextStack';

export interface AccessGovernancePolicyRequirementsCellProps {
  approvalCount: number;
  requiresEvidence: boolean;
}

export function AccessGovernancePolicyRequirementsCell({
  approvalCount,
  requiresEvidence,
}: AccessGovernancePolicyRequirementsCellProps) {
  const approvalRequirement = approvalCount > 0
    ? `${approvalCount} ${approvalCount === 1 ? 'aprobación' : 'aprobaciones'}`
    : '';
  const documentationRequirement = requiresEvidence ? 'Evidencia' : '';

  if (!approvalRequirement && !documentationRequirement) {
    return (
      <CellTextStack
        primary="Sin requisitos"
        primaryClassName="text-sm font-normal text-secondary-color truncate"
      />
    );
  }

  return (
    <CellTextStack
      primary={approvalRequirement || documentationRequirement}
      secondary={approvalRequirement ? documentationRequirement : undefined}
      primaryClassName="text-sm font-normal text-primary-color truncate"
    />
  );
}
