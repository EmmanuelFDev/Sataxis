import { CalendarClock, MessageSquare, UserRound, UserRoundCheck } from 'lucide-react';
import { RelativeDateTime } from '@/shared/ui/DateCell';
import { LinearPropertyRow } from '@/shared/ui/LabelAccordion/LabelAccordion';
import { OperationalDateCell } from '@/shared/ui/OperationalDateCell/OperationalDateCell';
import { Pill } from '@/shared/ui/Pill/Pill';
import { ExpandableText } from '@/shared/ui/ExpandableContent/ExpandableContent';
import { SystemUserCell } from '@/shared/ui/ReportUserCell/ReportUserCell';
import { approvalFlowStatusLabel, type ApprovalStep } from './approvalFlow';
import { ApprovalProgressList } from './ApprovalProgressList';

export function ApprovalProgress({ steps, layout = 'stacked' }: {
  steps: readonly ApprovalStep[];
  layout?: 'stacked' | 'properties';
}) {
  if (steps.length === 0) return null;

  const statusPill = (step: ApprovalStep) => (
    <Pill variant="slate" size="xs" glowColor={step.status === 'Approved' ? 'success' : step.status === 'Rejected' ? 'danger' : 'slate'} showIcon>
      {step.status === 'NotRequired' ? 'Nivel aprobado por otro' : approvalFlowStatusLabel(step.status)}
    </Pill>
  );
  const levelLabel = (step: ApprovalStep) => step.obligationId && step.approverType !== 'Group'
    ? `Nivel ${step.level} · ${step.approver}`
    : step.approverType === 'Group'
    ? `Grupo aprobador Nivel ${step.level}`
    : `Aprobador Nivel ${step.level}`;

  if (layout === 'properties') return (
    <ApprovalProgressList steps={steps} layout={layout} renderStep={(step, index, total) => {
        const sameApprovalActor = isSameApprovalActor(step);
        return <div role="listitem" aria-posinset={index + 1} aria-setsize={total} className="flex flex-col gap-2 py-2.5">
          <LinearPropertyRow label={levelLabel(step)} icon={<UserRoundCheck />} alignTop className="approval-progress-property">
            <div className="flex flex-wrap items-start gap-2">
              <ApprovalAssignee step={step} sameApprovalActor={sameApprovalActor} />
              {statusPill(step)}
            </div>
          </LinearPropertyRow>
          {step.decidedBy && !sameApprovalActor && <LinearPropertyRow label="Decisión tomada por" icon={<UserRound />} alignTop className="approval-progress-property">
            <ApprovalDecider step={step} username={step.decidedBy} />
          </LinearPropertyRow>}
          {step.comment && <LinearPropertyRow label="Comentario de decisión" icon={<MessageSquare />} alignTop className="approval-progress-property">
            <ExpandableText text={step.comment} label="comentario de decisión" />
          </LinearPropertyRow>}
          {step.decidedAt && <LinearPropertyRow label="Fecha de decisión" icon={<CalendarClock />} className="approval-progress-property">
            <OperationalDateCell value={step.decidedAt} />
          </LinearPropertyRow>}
        </div>;
      }} />
  );

  return <section className="mt-4 flex flex-col border-t border-soft pt-4" aria-label="Avance de aprobación">
    <h3 className="m-0 pb-3 text-sm font-semibold text-primary-color">Avance de aprobación</h3>
    <ApprovalProgressList steps={steps} layout={layout} renderStep={(step, index, total) => {
      const sameApprovalActor = isSameApprovalActor(step);
      return <div role="listitem" aria-posinset={index + 1} aria-setsize={total}
        className="grid min-w-0 grid-cols-[minmax(0,1fr)_auto] gap-x-3 gap-y-2 rounded-xl border border-soft px-3 py-3">
        <p className="m-0 min-w-0 break-words text-sm font-semibold text-primary-color">{levelLabel(step)}</p>
        <div className="shrink-0 pt-0.5">{statusPill(step)}</div>
        <div className="col-span-2 min-w-0">
          <ApprovalAssignee step={step} sameApprovalActor={sameApprovalActor} />
        </div>
        {step.decidedBy && !sameApprovalActor && <div className="col-span-2 flex min-w-0 flex-col gap-1 text-sm text-secondary-color">
          <span>Decisión tomada por</span>
          <ApprovalDecider step={step} username={step.decidedBy} />
        </div>}
        {step.comment && <div className="col-span-2 flex min-w-0 flex-col gap-1 text-sm text-secondary-color">
          <span>Comentario de decisión</span>
          <ExpandableText text={step.comment} label="comentario de decisión" />
        </div>}
        {step.decidedAt && <footer className="col-span-2 text-xs text-secondary-color">
          <RelativeDateTime value={step.decidedAt} />
        </footer>}
      </div>;
    }} />
  </section>;
}

function ApprovalAssignee({ step, sameApprovalActor }: { step: ApprovalStep; sameApprovalActor: boolean }) {
  const personName = step.approverPersonName ?? (sameApprovalActor ? step.decidedByPersonName : undefined);
  const accountDisplayName = step.approverAccountDisplayName ?? (sameApprovalActor ? step.decidedByAccountDisplayName : undefined);
  const label = step.approverType === 'Group' ? 'Grupo'
    : step.approverUsername ? (personName ? 'Cuenta / Persona' : 'Cuenta') : 'Aprobador designado';
  return <div className="flex min-w-0 flex-col gap-1 text-sm text-secondary-color">
    <span>{label}</span>
    {step.approverUsername
      ? <SystemUserCell username={step.approverUsername} personName={personName ?? undefined}
          accountDisplayName={accountDisplayName ?? undefined} layout="inline" />
      : <span className="break-words text-primary-color">{step.approver}</span>}
  </div>;
}

function ApprovalDecider({ step, username }: { step: ApprovalStep; username: string }) {
  return <SystemUserCell username={username} personName={step.decidedByPersonName ?? undefined}
    accountDisplayName={step.decidedByAccountDisplayName ?? undefined} layout="inline" />;
}

function isSameApprovalActor(step: ApprovalStep): boolean {
  return Boolean(step.approverUsername && step.decidedBy)
    && step.decidedBy!.localeCompare(step.approverUsername!, 'es', { sensitivity: 'base' }) === 0;
}
