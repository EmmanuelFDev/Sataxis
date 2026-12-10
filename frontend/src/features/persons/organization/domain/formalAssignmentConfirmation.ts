import { approvalPreviewConfirmation, type ApprovalPreview } from '@/shared/governed-operations/approvalPreview';
import { logicalAccountResolutionSummary, type LogicalAccountRequirementDecision } from '@/shared/governed-operations/logicalAccountRequirement';

export function formalAssignmentConfirmation(preview: ApprovalPreview, message: string,
  decisions?: LogicalAccountRequirementDecision[]) {
  const summary = logicalAccountResolutionSummary(preview.logicalAccountRequirements ?? [], decisions);
  const previewMessage = [message, summary].filter(Boolean).join('\n\n');
  return approvalPreviewConfirmation(preview, previewMessage)?.message ?? previewMessage;
}
