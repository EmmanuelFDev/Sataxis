import { CellTextStack } from '@/shared/ui/CellTextStack/CellTextStack';
import { LinearPropertyRow } from '@/shared/ui/LabelAccordion/LabelAccordion';
import { Pill } from '@/shared/ui/Pill/Pill';
import { CheckCircle2, FileText, ShieldCheck } from 'lucide-react';
import { approvalFlowStatusLabel, approvalPolicyDisplayName, type ApprovalFlow } from './approvalFlow';
import { ApprovalProgress } from './ApprovalProgress';

export function ApprovalFlowSummary({ flow, compact = false, layout = 'stacked', showDecisionBlockReason = true, showStatus = true, showOperationLabel = true, showPolicyName = true, showProgress = true }: {
  flow: ApprovalFlow;
  compact?: boolean;
  layout?: 'stacked' | 'properties';
  showDecisionBlockReason?: boolean;
  showStatus?: boolean;
  showOperationLabel?: boolean;
  showPolicyName?: boolean;
  showProgress?: boolean;
}) {
  const reason = flow.resolutionIssue || flow.decisionBlockReason;
  const showPendingBlockReason = showDecisionBlockReason
    && (flow.status === 'Pending' || flow.resolutionBlocked)
    && !flow.canApprove
    && !flow.canReject
    && reason;
  const required = flow.requiredDecisionCount === undefined ? flow.requiredApprovalCount : flow.requiredDecisionCount;
  const status = <div className="flex flex-wrap items-center gap-2">
    <Pill variant="slate" size="xs" glowColor={flow.status === 'Approved' ? 'success' : flow.status === 'Rejected' ? 'danger' : 'slate'} showIcon>
      {flow.resolutionBlocked && flow.status !== 'Superseded' ? 'Aprobación bloqueada' : approvalFlowStatusLabel(flow.status)}
    </Pill>
    {required === null && <span className="text-sm text-secondary-color">Cantidad de decisiones sin resolver</span>}
    {required !== null && required > 0 && <span className="text-sm text-secondary-color">{flow.approvalCount} de {required} aprobaciones</span>}
    {flow.configuredLevelCount !== undefined && flow.configuredLevelCount > 0 && flow.configuredLevelCount !== required && (
      <span className="text-sm text-secondary-color">{flow.configuredLevelCount} {flow.configuredLevelCount === 1 ? 'nivel configurado' : 'niveles configurados'}</span>
    )}
  </div>;
  if (layout === 'properties') return <div className="min-w-0 flex flex-col gap-0.5">
    {showOperationLabel && <LinearPropertyRow label="Operación" icon={<FileText />}>
      {flow.operationLabel}
    </LinearPropertyRow>}
    {showPolicyName && <LinearPropertyRow label="Política aplicada" icon={<ShieldCheck />}>
      {approvalPolicyDisplayName(flow.policyName)}
    </LinearPropertyRow>}
    {showStatus && <LinearPropertyRow label="Estado de aprobación" icon={<CheckCircle2 />}>
      {status}
    </LinearPropertyRow>}
    {showPendingBlockReason && <p className="m-0 py-1.5 text-sm leading-relaxed text-secondary-color">{reason}</p>}
    {showProgress && flow.steps && <ApprovalProgress key={flow.workflowId ?? undefined} steps={flow.steps} layout="properties" />}
  </div>;
  return <div className="min-w-0 flex flex-col gap-2">
    {!compact && (showOperationLabel || showPolicyName) && <CellTextStack
      primary={showOperationLabel ? flow.operationLabel : approvalPolicyDisplayName(flow.policyName)}
      secondary={showOperationLabel && showPolicyName ? approvalPolicyDisplayName(flow.policyName) : undefined} wrap
      primaryClassName={showOperationLabel ? 'text-primary-color text-sm font-medium' : 'text-primary-color text-sm font-normal'}
      secondaryClassName="text-primary-color text-sm font-normal" />}
    {showStatus && status}
    {showPendingBlockReason && <p className="m-0 text-sm leading-relaxed text-secondary-color">{reason}</p>}
    {showProgress && flow.steps && <ApprovalProgress key={flow.workflowId ?? undefined} steps={flow.steps} />}
  </div>;
}
