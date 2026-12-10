export interface ApprovalDecisionTarget {
  obligationId: string;
  cycleId: string;
  rowVersion: string;
}

export interface ApprovalStep {
  level: number; approver: string; approverType?: 'User' | 'Group' | 'Unknown' | string;
  status: string; decidedBy: string | null; comment: string | null; decidedAt: string | null;
  obligationId?: string | null;
  cycleId?: string | null;
  rowVersion?: string | null;
  approverUsername?: string | null;
  approverPersonName?: string | null;
  approverAccountDisplayName?: string | null;
  decidedByPersonName?: string | null;
  decidedByAccountDisplayName?: string | null;
}

export interface ApprovalFlow {
  workflowId: string | null;
  operationLabel: string;
  policyName: string;
  status: string;
  requiredApprovalCount: number;
  approvalCount: number;
  currentLevel: number | null;
  canApprove: boolean;
  canReject: boolean;
  currentUserDecision?: string | null;
  decisionBlockReason?: string;
  steps?: ApprovalStep[];
  eligibleObligationIds?: string[];
  resolutionBlocked?: boolean;
  configuredLevelCount?: number;
  requiredDecisionCount?: number | null;
  resolutionIssue?: string | null;
}

export interface ApprovalCycleHistory {
  id: string;
  startedAt: string;
  endedAt: string | null;
  flows: ApprovalFlow[];
}

export interface ApprovalDecisionAvailability {
  canApprove: boolean;
  canReject: boolean;
  blockReason?: string;
}

const approvalFlowStatuses: Record<string, string> = {
  Pending: 'Pendiente',
  Approved: 'Aprobado',
  Rejected: 'Rechazado',
  Cancelled: 'Cancelado',
  Superseded: 'Versión anterior',
  NotRequired: 'Sin aprobación requerida',
  Unavailable: 'No disponible',
  Waiting: 'En espera',
};

export function approvalFlowStatusLabel(status: string): string {
  return approvalFlowStatuses[status] ?? 'Estado no disponible';
}

export function approvalPolicyDisplayName(policyName: string): string {
  return policyName.trim().replace(/\s+Mod\s+atributos$/iu, ' · Modificación de atributos');
}

export function approvalFlowsStatusSummary(flows: readonly ApprovalFlow[]): string | undefined {
  if (flows.length === 0) return undefined;
  if (flows.some(flow => flow.resolutionBlocked)) return 'Aprobación bloqueada';
  const status = flows.some(flow => flow.status === 'Rejected')
    ? 'Rejected'
    : flows.some(flow => flow.status === 'Pending')
      ? 'Pending'
      : flows.every(flow => flow.status === 'Approved')
        ? 'Approved'
        : flows[0].status;
  const requiredApprovalCount = flows.reduce((total, flow) => total + flow.requiredApprovalCount, 0);
  const approvalCount = flows.reduce((total, flow) => total + flow.approvalCount, 0);
  const progress = requiredApprovalCount > 0
    ? ` (${approvalCount} de ${requiredApprovalCount} aprobaciones)`
    : '';
  return `${approvalFlowStatusLabel(status)}${progress}`;
}

/**
 * Proyecta para la UI la capacidad que el backend ya calculó en cada flujo.
 * No reimplementa reglas de negocio: sólo evita que cada superficie combine
 * CanApprove, CanReject y DecisionBlockReason de una manera diferente.
 */
export function approvalDecisionAvailability(
  flows: readonly ApprovalFlow[],
  fallback?: ApprovalDecisionAvailability,
): ApprovalDecisionAvailability {
  if (flows.length === 0) return fallback ?? { canApprove: false, canReject: false };
  const pending = flows.filter(flow => flow.status === 'Pending');
  const canApprove = pending.some(flow => flow.canApprove);
  const canReject = pending.some(flow => flow.canReject);
  const blockReason = canApprove || canReject
    ? undefined
    : pending.find(flow => flow.decisionBlockReason)?.decisionBlockReason
      ?? flows.find(flow => flow.decisionBlockReason)?.decisionBlockReason
      ?? fallback?.blockReason;
  return { canApprove, canReject, blockReason };
}
