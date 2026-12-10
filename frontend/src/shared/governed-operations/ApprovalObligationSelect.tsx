import CustomSelect from '@/components/ui/selects/CustomSelect/CustomSelect';
import { FormLayout } from '@/shared/ui/FormLayout';
import type { ApprovalDecisionTarget, ApprovalFlow } from './approvalFlow';

function eligibleApprovalSteps(flow: ApprovalFlow | null | undefined) {
  return flow?.steps?.filter(step => step.obligationId && flow.eligibleObligationIds?.includes(step.obligationId)) ?? [];
}

export function approvalDecisionTarget(flow: ApprovalFlow | null | undefined, selectedId: string): ApprovalDecisionTarget | undefined {
  const eligible = eligibleApprovalSteps(flow);
  const step = eligible.length === 1 ? eligible[0] : eligible.find(item => item.obligationId === selectedId);
  return step?.obligationId && step.cycleId && step.rowVersion
    ? { obligationId: step.obligationId, cycleId: step.cycleId, rowVersion: step.rowVersion }
    : undefined;
}

export function ApprovalObligationSelect({ flow, value, onChange, disabled }: {
  flow?: ApprovalFlow | null; value: string; onChange: (id: string) => void; disabled?: boolean;
}) {
  const eligible = eligibleApprovalSteps(flow);
  if (eligible.length < 2) return null;
  const responsibilitiesOnly = eligible.every(step => step.approverType === 'Responsible');
  return <FormLayout.Item label={responsibilitiesOnly ? 'Responsabilidad a decidir' : 'Designación para votar'} required>
    <CustomSelect name="approval-obligation" size="full" disabled={disabled} value={value}
      options={[{ value: '', label: responsibilitiesOnly ? 'Seleccionar responsabilidad' : 'Seleccionar designación' },
        ...eligible.map(step => ({ value: step.obligationId!, label: step.approver }))]}
      onChange={event => onChange(event.target.value)} />
  </FormLayout.Item>;
}
