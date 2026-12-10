import React from 'react';
import {
  FileText,
  AlertTriangle,
  CheckCircle,
} from 'lucide-react';
import { AdaptiveGrid } from '@/shared/ui/AdaptiveGrid';
import { LabelAccordion, LinearPropertyRow } from '@/shared/ui/LabelAccordion/LabelAccordion';
import { CodeBlock } from '@/shared/ui/CodeBlock/CodeBlock';
import { getModelChangeResultLines, getModelChangeStatusPresentation } from '../../../domain/accessChangeTask.presentation';
import type { AccessChangeTask } from '../../../domain/accessChangeTask.types';

export interface AccessChangeTaskResultTabProps {
  task: AccessChangeTask;
}

export const AccessChangeTaskResultTab: React.FC<AccessChangeTaskResultTabProps> = ({ task }) => {
  const resultLines = getModelChangeResultLines(task);
  const hasPayload = Boolean(task.payloadJson && task.payloadJson !== '{}');
  const hasResult = Boolean(task.resultJson && task.resultJson !== '{}');
  const snapshot = task.snapshot;

  return (
    <AdaptiveGrid
      cols={{ base: 1, md: 2 }}
      breakpoints={{ md: 660 }}
      gap="gap-x-10 gap-y-6"
      className="items-start"
    >
      {/* Columna Izquierda: Resumen Funcional y Resultados */}
      <div className="space-y-6">
        <LabelAccordion title="Resultado Funcional" defaultOpen>
          <LinearPropertyRow
            label="Estado general"
            tooltip="Resultado semántico consolidado de la operación."
            icon={<CheckCircle className="w-3.5 h-3.5" />}
          >
            <span>{getModelChangeStatusPresentation(task).label}</span>
          </LinearPropertyRow>

          <div className="space-y-2 py-2">
            <span className="text-xs font-semibold text-secondary-color uppercase tracking-wider">
              Diagnóstico y progreso
            </span>
            <div className="p-3 rounded-xl bg-muted border border-soft text-xs text-primary-color space-y-1">
              {resultLines.map((line, idx) => (
                <div key={idx} className="leading-relaxed">
                  {line}
                </div>
              ))}
            </div>
          </div>

          {task.errorMessage && (
            <div className="space-y-2">
              <span className="text-xs font-semibold text-rose-600  uppercase tracking-wider flex items-center gap-1.5">
                <AlertTriangle className="size-3.5" /> Error informado
              </span>
              <CodeBlock
                code={task.errorMessage}
                language="text"
                filename="Detalle de error"
                collapsible={false}
                wrapLines
              />
            </div>
          )}
        </LabelAccordion>

        {hasResult && (
          <LabelAccordion title="Resultado técnico (JSON)" defaultOpen>
            <CodeBlock
              code={task.resultJson}
              language="json"
              filename="Resultado técnico"
              collapsible
              defaultCollapsed
              wrapLines
            />
          </LabelAccordion>
        )}
      </div>

      {/* Columna Derecha: Solicitud Técnica y Snapshot */}
      <div className="space-y-6">
        <LabelAccordion title="Datos de la solicitud" defaultOpen>
          <LinearPropertyRow
            label="Resumen de solicitud"
            tooltip="Descripción técnica resumida del cambio registrado."
            icon={<FileText className="w-3.5 h-3.5" />}
          >
            <span>{task.summary || 'Sin resumen registrado'}</span>
          </LinearPropertyRow>

          {hasPayload && (
            <div className="mt-3">
              <CodeBlock
                code={task.payloadJson}
                language="json"
                filename="Datos de la solicitud"
                collapsible
                defaultCollapsed
                wrapLines
              />
            </div>
          )}
        </LabelAccordion>

        {snapshot && (
          <LabelAccordion title="Estado registrado" defaultOpen>
            <div className=' flex flex-col gap-3'>
              {snapshot.beforeJson && snapshot.beforeJson !== '{}' && (
                <CodeBlock
                  code={snapshot.beforeJson}
                  language="json"
                  filename="Estado anterior"
                  collapsible
                  defaultCollapsed
                  wrapLines
                />
              )}

              {snapshot.afterJson && snapshot.afterJson !== '{}' && (
                <CodeBlock
                  code={snapshot.afterJson}
                  language="json"
                  filename="Estado propuesto"
                  collapsible
                  defaultCollapsed
                  wrapLines
                />
              )}

              {snapshot.effectiveJson && snapshot.effectiveJson !== '{}' && (
                <CodeBlock
                  code={snapshot.effectiveJson}
                  language="json"
                  filename="Estado aplicado"
                  collapsible
                  defaultCollapsed
                  wrapLines
                />
              )}

              {snapshot.reversalJson && snapshot.reversalJson !== '{}' && (
                <CodeBlock
                  code={snapshot.reversalJson}
                  language="json"
                  filename="Datos de reversión"
                  collapsible
                  defaultCollapsed
                  wrapLines
                />
              )}
            </div>
          </LabelAccordion>
        )}
      </div>
    </AdaptiveGrid>
  );
};
