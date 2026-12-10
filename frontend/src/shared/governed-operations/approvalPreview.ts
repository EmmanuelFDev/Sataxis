import { api } from '@/services/api';
import type { FormSubmissionConfirmation } from '@/shared/forms/confirmFormSubmission';
import type { LogicalAccountRequirementStatus } from './logicalAccountRequirement';

export interface LogicalAccountRequirementPreview {
  applicationId: string;
  applicationName: string;
  connectorId: string;
  connectorName: string;
  effectiveAt: string;
  isReturn: boolean;
  status: LogicalAccountRequirementStatus;
  proposedName: string | null;
  nameIssue: string | null;
  previewVersion: string;
  reusableAccountId?: string | null;
  technicalPlatformName?: string | null;
  suggestedAssignee?: { id: string; label: string } | null;
  technicalConnectionId?: string | null;
  technicalConnectionName?: string | null;
  candidates?: LogicalAccountCandidate[] | null;
  automaticExistingLink?: boolean;
}

export interface LogicalAccountCandidate {
  accountId: string;
  username: string;
  domain: string | null;
  canLinkAutomatically: boolean;
}

export interface ApprovalPreview {
  logicalAccountRequirements?: LogicalAccountRequirementPreview[];
  flows: {
    operation: string;
    policy: string;
    configuredLevelCount: number;
    requiredDecisionCount: number | null;
    allowMultipleFunctions: boolean;
    issue: string | null;
    assignees: { level: number; label: string; username: string | null; personName: string | null; group: string | null; isAlternative?: boolean }[];
  }[];
}

export function approvalPreviewConfirmation(preview: ApprovalPreview, message: string): FormSubmissionConfirmation | undefined {
  if (preview.flows.length === 0) return undefined;
  return { message: [message, approvalPreviewText(preview)].join('\n\n') };
}

export function approvalPreviewText(preview: ApprovalPreview): string {
  if (preview.flows.length === 0) return '';
  const flows = preview.flows.map(flow => {
    const lines: string[] = [];
    if (flow.issue) {
      lines.push(`Aprobación bloqueada: ${flow.issue}`);
    }
    const approvers = flow.assignees.map(assignee => {
      const username = assignee.username;
      const personName = assignee.personName || (assignee.label !== username ? assignee.label : null);
      if (username && personName) {
        return `${username} (${personName})`;
      }
      return username || personName || assignee.group || assignee.label || '';
    }).filter(Boolean);
    if (approvers.length > 0) {
      lines.push(`Requiere aprobación: ${approvers.join(', ')}`);
    }
    return lines.join('\n');
  });
  return [...flows, ''].join('\n\n');
}

export type CatalogApprovalOperation = 'Activate' | 'Deactivate' | 'Delete';

export function readCatalogApprovalPreview(entityType: string, entityId: string, operation: CatalogApprovalOperation,
  rowVersion?: string | null, signal?: AbortSignal): Promise<ApprovalPreview> {
  return api.post<ApprovalPreview>('/api/modelapprovalpreview', { entityType, entityId, operation, rowVersion }, { signal: signal, query: true });
}

export async function catalogApprovalMessage(required: boolean, entityType: string, entityId: string,
  operation: CatalogApprovalOperation, message: string, rowVersion?: string | null): Promise<string> {
  if (!required) return message;
  const preview = await readCatalogApprovalPreview(entityType, entityId, operation, rowVersion);
  return approvalPreviewConfirmation(preview, message)?.message ?? message;
}
