import type { ReactNode } from 'react';
import { ApprovalFlowSummary } from './ApprovalFlowSummary';
import { ApprovalRejectionNotice } from './ApprovalRejectionNotice';
import { approvalFlowsStatusSummary, type ApprovalFlow } from './approvalFlow';
import { ChangeReviewSection } from './ChangeReviewSection';
import type { ChangeReviewContext } from './changeReview';
import type { ChangeReviewResourceNavigation } from './ChangeReviewResource';
import type { ChangeReviewDisplayField } from './ChangeReviewSection';

export function ApprovalRequestReview({
  context,
  flows,
  status,
  eventDate,
  eventDateLabel,
  additionalFields,
  beforeApproval,
  afterContext,
  loading = false,
  error = false,
  showDecisionBlockReason = true,
  showProgress = true,
  showPolicyNames = true,
  rejectionSourceType,
  renderFlowAction,
  onNavigate,
}: {
  context?: ChangeReviewContext | null;
  flows: readonly ApprovalFlow[];
  status?: ReactNode;
  eventDate?: ReactNode;
  eventDateLabel?: string;
  additionalFields?: readonly ChangeReviewDisplayField[];
  beforeApproval?: ReactNode;
  afterContext?: ReactNode;
  loading?: boolean;
  error?: boolean;
  showDecisionBlockReason?: boolean;
  showProgress?: boolean;
  showPolicyNames?: boolean;
  rejectionSourceType?: string;
  renderFlowAction?: (flow: ApprovalFlow, index: number) => ReactNode;
  onNavigate?: (target: ChangeReviewResourceNavigation) => void;
}) {
  const flowRows = flows.map((flow, index) => {
    const action = renderFlowAction?.(flow, index);
    const normalizedPolicyName = flow.policyName.trim().toLocaleLowerCase('es');
    const showPolicyName = showPolicyNames && normalizedPolicyName.length > 0
      && normalizedPolicyName !== 'política de aprobación de la solicitud';
    const showOperationLabel = flows.length > 1;
    const hasDecisionDetail = Boolean(showDecisionBlockReason
      && flow.status === 'Pending'
      && !flow.canApprove
      && !flow.canReject
      && flow.decisionBlockReason);
    return {
      flow, index, action, showPolicyName, showOperationLabel,
      visible: !context || showPolicyName || showOperationLabel || hasDecisionDetail || Boolean(action)
        || (showProgress && Boolean(flow.steps?.length))
    };
  }).filter(row => row.visible);
  const sectionTitle = flowRows.length > 1
    ? 'Aprobaciones requeridas'
    : flowRows[0]?.showPolicyName && !flowRows[0].showOperationLabel
      ? 'Política aplicada'
      : 'Aprobación';
  return <>
    <ChangeReviewSection
      context={context}
      eventDate={eventDate}
      eventDateLabel={eventDateLabel}
      additionalFields={additionalFields}
      status={status ?? approvalFlowsStatusSummary(flows)}
      statusLabel="Estado de aprobación"
      observationsLabel="Información adicional"
      loading={loading}
      error={error}
      onNavigate={onNavigate}
    />
    {beforeApproval}
    {afterContext}
    {flows.length > 0 && (flowRows.length > 0 || rejectionSourceType) && <section aria-label="Aprobación" className="flex flex-col gap-0 border-t border-soft py-4">
      <div className="flex flex-col gap-1">
        <h3 className="m-0 text-sm font-semibold text-primary-color">{sectionTitle}</h3>
        {flowRows.length > 1 && <p className="m-0 text-sm text-secondary-color">
          Cada operación se revisa y se decide por separado.
        </p>}
      </div>
      {flowRows.length > 0 && <div className={flowRows.length > 1 ? 'divide-y divide-[var(--border-soft)]' : undefined}>
        {flowRows.map(({ flow, index, action, showPolicyName, showOperationLabel }) => <div
          key={flow.workflowId ?? `${flow.operationLabel}-${flow.policyName}-${index}`}
          role="group"
          aria-label={showPolicyName ? `${flow.operationLabel} · ${flow.policyName}` : flow.operationLabel}
          className={flowRows.length > 1
            ? 'flex flex-col gap-3 py-3'
            : 'flex flex-col gap-2'}
        >
          <ApprovalFlowSummary
            flow={flow}
            showDecisionBlockReason={showDecisionBlockReason}
            showStatus={!context}
            showOperationLabel={showOperationLabel}
            showPolicyName={showPolicyName}
            showProgress={showProgress}
          />
          {action}
        </div>)}
      </div>}
      {rejectionSourceType && <ApprovalRejectionNotice sourceType={rejectionSourceType} />}
    </section>}
  </>;
}
