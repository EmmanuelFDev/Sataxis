import { LabelAccordion } from '@/shared/ui/LabelAccordion/LabelAccordion';
import { OperationalDateCell } from '@/shared/ui/OperationalDateCell/OperationalDateCell';
import { ApprovalFlowSummary } from './ApprovalFlowSummary';
import type { ApprovalCycleHistory } from './approvalFlow';

export function PreviousApprovalCycles({ cycles }: { cycles?: ApprovalCycleHistory[] }) {
  if (!cycles?.length) return null;
  return <LabelAccordion title="Ciclos de aprobación anteriores" className="border-b border-soft pb-4">
    <div className="divide-y divide-[var(--border-soft)]">
      {cycles.map(cycle => <section key={cycle.id} className="space-y-4 py-4">
        <div className="flex flex-wrap gap-x-4 text-sm text-secondary-color">
          <span>Inicio <OperationalDateCell value={cycle.startedAt} /></span>
          {cycle.endedAt && <span>Sustituido <OperationalDateCell value={cycle.endedAt} /></span>}
        </div>
        {cycle.flows.map(flow => <ApprovalFlowSummary key={flow.workflowId} flow={flow} layout="properties" />)}
      </section>)}
    </div>
  </LabelAccordion>;
}
