import { ChangeReviewSection } from '@/shared/governed-operations/ChangeReviewSection';
import { ChangeReviewResource } from '@/shared/governed-operations/ChangeReviewResource';
import { ApprovalFlowSummary } from '@/shared/governed-operations/ApprovalFlowSummary';
import { PreviousApprovalCycles } from '@/shared/governed-operations/ApprovalCycleHistory';
import React from 'react';
import {
  Layers,
  Hash,
  Clock,
  Calendar,
  AlertCircle,
} from 'lucide-react';
import { LabelAccordion, LinearPropertyRow } from '@/shared/ui/LabelAccordion/LabelAccordion';
import { CopyButton } from '@/shared/ui/Buttons/CopyButton';
import { OperationalDateCell } from '@/shared/ui/OperationalDateCell/OperationalDateCell';
import { translateJobType } from '@/features/worker-operations/domain/workerOperationPresentation';
import type { AccessChangeTask } from '../../../domain/accessChangeTask.types';
import { AccessChangeTaskFailurePreview } from './AccessChangeTaskFailurePreview';

export interface AccessChangeTaskSummaryTabProps {
  task: AccessChangeTask;
  onOpenErrors?: () => void;
}

export const AccessChangeTaskSummaryTab: React.FC<AccessChangeTaskSummaryTabProps> = ({ task, onOpenErrors }) => {
  return (
    <div className="flex min-w-0 flex-col gap-4">
      {onOpenErrors && <AccessChangeTaskFailurePreview task={task} onOpenErrors={onOpenErrors} />}

      <LabelAccordion
        title="Resumen del cambio"
        defaultOpen
        className="max-w-[720px] border-b border-soft pb-6"
        contentClassName="space-y-3"
      >
        <ChangeReviewResource context={task.changeContext} linked layout="stacked" />
        <ChangeReviewSection context={task.changeContext} showResource={false} />
      </LabelAccordion>

      <div className="flex max-w-4xl min-w-0 flex-col ">
        {task.approvalRequirements.length > 0 && (
          <LabelAccordion
            title="Gobierno y aprobación"
            defaultOpen
            className="border-b border-soft"
            contentClassName="!space-y-0 divide-y divide-[var(--border-soft)]"
          >
            {task.approvalRequirements.map((flow, index) => (
              <div
                key={flow.workflowId ?? flow.scopeKey ?? `${flow.operationType}-${index}`}
                className="py-4"
              >
                <ApprovalFlowSummary flow={flow} layout="properties" />
              </div>
            ))}
          </LabelAccordion>
        )}

        <PreviousApprovalCycles cycles={task.previousApprovalCycles} />
        <LabelAccordion
          title="Clasificación"
          defaultOpen
          className={task.approvalRequirements.length > 0
            ? 'border-b border-soft py-5'
            : 'border-b border-soft pb-5'}
        >
          <LinearPropertyRow
            label="Tipo de cambio"
            tooltip="Tipo de trabajo operacional registrado en el sistema."
            icon={<Layers className="w-3.5 h-3.5" />}
          >
            <span>{task.jobType ? translateJobType(task.jobType) : 'Cambio de modelo'}</span>
          </LinearPropertyRow>

          <LinearPropertyRow
            label="Prioridad"
            tooltip="Prioridad de ejecución configurada."
            icon={<AlertCircle className="w-3.5 h-3.5" />}
          >
            <span>Normal</span>
          </LinearPropertyRow>
        </LabelAccordion>

        <LabelAccordion title="Tiempos y trazabilidad" defaultOpen className="pt-5">
          <LinearPropertyRow
            label="Solicitud registrada"
            tooltip="Momento en que fue registrada la propuesta de cambio."
            icon={<Calendar className="w-3.5 h-3.5" />}
          >
            <OperationalDateCell value={task.createdAt} fallback="-" />
          </LinearPropertyRow>

          <LinearPropertyRow
            label="Inicio de ejecución"
            tooltip="Momento en que el Worker inició el procesamiento."
            icon={<Clock className="w-3.5 h-3.5" />}
          >
            <OperationalDateCell value={task.startedAt} fallback="-" />
          </LinearPropertyRow>

          <LinearPropertyRow
            label="Fin de ejecución"
            tooltip="Momento en que concluyó la ejecución o falló."
            icon={<Clock className="w-3.5 h-3.5" />}
          >
            <OperationalDateCell value={task.finishedAt} fallback="-" />
          </LinearPropertyRow>

          <LinearPropertyRow
            label="ID de correlación"
            tooltip="Identificador de la solicitud HTTP o sesión que originó esta tarea."
            icon={<Hash className="w-3.5 h-3.5" />}
          >
            {task.correlationId ? (
              <div className="flex min-w-0 items-center gap-1.5">
                <span className="select-text break-all font-mono text-xs">
                  {task.correlationId}
                </span>
                <CopyButton
                  text={task.correlationId}
                  label="Copiar correlación"
                  copiedLabel="Copiado"
                  showText={false}
                  tooltipText="Copiar correlación"
                  size="xs"
                  className="shrink-0 !border-0 !bg-transparent !p-0.5"
                />
              </div>
            ) : (
              '—'
            )}
          </LinearPropertyRow>
        </LabelAccordion>
      </div>
    </div>
  );
};
