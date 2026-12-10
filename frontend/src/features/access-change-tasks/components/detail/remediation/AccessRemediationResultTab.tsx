import React from 'react';
import {
  FileText,
  AlertTriangle,
  FileCheck,
  CheckCircle,
} from 'lucide-react';
import { AdaptiveGrid } from '@/shared/ui/AdaptiveGrid';
import { LabelAccordion, LinearPropertyRow } from '@/shared/ui/LabelAccordion/LabelAccordion';
import { CodeBlock } from '@/shared/ui/CodeBlock/CodeBlock';
import { Pill } from '@/shared/ui/Pill/Pill';
import { formatOperationReasonOrigin } from '@/shared/governed-operations/operationReasonPresentation';
import {
  getRemediationResultLines,
  getRemediationStatusPresentation,
  parseRemediationResultSummary,
} from '../../../domain/accessRemediationTask.presentation';
import type { AccessRemediationTask } from '../../../domain/accessRemediationTask.types';

export interface AccessRemediationResultTabProps {
  task: AccessRemediationTask;
}

export const AccessRemediationResultTab: React.FC<AccessRemediationResultTabProps> = ({ task }) => {
  const resultLines = getRemediationResultLines(task);
  const parsedSummary = parseRemediationResultSummary(task.resultSummary);

  return (
    <AdaptiveGrid
      cols={{ base: 1, md: 1 }}
      gap="gap-x-10 gap-y-6"
      className="items-start"
    >
      {/* Columna Izquierda: Solicitud y Justificación */}
      <div className="space-y-6">
        <LabelAccordion title="Acción y Motivo" defaultOpen>
          <LinearPropertyRow
            label="Acción recomendada"
            tooltip="Acción sugerida automáticamente por el motor de gobierno."
            icon={<FileCheck className="w-3.5 h-3.5" />}
          >
            <span>{task.recommendedAction || 'Remediación del acceso'}</span>
          </LinearPropertyRow>

          <div className="space-y-1.5 py-1">
            <span className="text-xs font-semibold text-secondary-color uppercase tracking-wider">
              Motivo
            </span>
            <p className="text-xs text-primary-color p-2.5 rounded bg-muted border border-soft leading-relaxed">
              {task.justification || 'Sin motivo registrado'}
            </p>
          </div>
          <LinearPropertyRow label="Procedencia del Motivo"><span>{formatOperationReasonOrigin(task.operationReasonContext?.origin)}</span></LinearPropertyRow>

          <LinearPropertyRow
            label="Referencia de evidencia"
            tooltip="Ticket, identificador o archivo probatorio de la remediación."
            icon={<FileText className="w-3.5 h-3.5" />}
          >
            <span>{task.evidenceReference || 'No registrada'}</span>
          </LinearPropertyRow>
        </LabelAccordion>
      </div>

      {/* Columna Derecha: Resultado y Diagnóstico */}
      <div className="space-y-6">
        <LabelAccordion title="Resultado Operativo" defaultOpen>
          {task.sapRecovery && task.status === 'Failed' && (
            <LinearPropertyRow label="Recuperación SAP">
              <span>{task.sapRecovery.resolvedAt
                ? 'Bloqueo resuelto mediante consulta y confirmación registrada. El fallo original se conserva.'
                : 'Envío registrado. Si el resultado quedó incierto, requiere recuperación antes de nuevas escrituras.'}</span>
            </LinearPropertyRow>
          )}
          <LinearPropertyRow
            label="Estado general"
            tooltip="Estado consolidado de la remediación."
            icon={<CheckCircle className="w-3.5 h-3.5" />}
          >
            <span>{getRemediationStatusPresentation(task.status).label}</span>
          </LinearPropertyRow>

          <div className="space-y-2 py-1">
            <span className="text-xs font-semibold text-secondary-color uppercase tracking-wider">
              Diagnóstico y progreso
            </span>
            {parsedSummary.isJson && parsedSummary.operations && parsedSummary.operations.length > 0 ? (
              <div className="space-y-2">
                {parsedSummary.operations.map((op, idx) => (
                  <div key={idx} className="p-3 rounded bg-muted border border-soft text-xs space-y-1.5">
                    <div className="flex items-center justify-between gap-2">
                      <div className="flex items-center gap-2">
                        <span className="font-semibold text-primary-color">
                          Conector {op.connectorCode || 'Conector'}
                        </span>
                        {op.status && (
                          <Pill
                            variant="slate"
                            showIcon
                            glowColor={op.status.toLowerCase() === 'failed' ? 'danger' : 'neutral'}
                            size="xs"
                          >
                            {getRemediationStatusPresentation(op.status).label}
                          </Pill>
                        )}
                      </div>
                      {op.failureCode && (
                        <span className="font-mono text-[10px] text-muted-foreground">
                          {op.failureCode}
                        </span>
                      )}
                    </div>
                    {op.message && (
                      <p className="text-secondary-color leading-relaxed">
                        {op.message}
                      </p>
                    )}
                  </div>
                ))}
                {task.executionProgressMessage && (
                  <div className="px-3 py-2 rounded bg-muted/50 border border-soft text-xs text-secondary-color">
                    {task.executionProgressMessage}
                  </div>
                )}
              </div>
            ) : (
              <div className="p-3 rounded bg-muted border border-soft text-xs text-primary-color space-y-1">
                {resultLines.length > 0 ? (
                  resultLines.map((line, idx) => (
                    <div key={idx} className="leading-relaxed">
                      {line}
                    </div>
                  ))
                ) : (
                  <div className="text-secondary-color">Sin diagnóstico registrado.</div>
                )}
              </div>
            )}
          </div>

          {parsedSummary.isJson && parsedSummary.rawJson && (
            <div className="space-y-2">
              <span className="text-xs font-semibold text-secondary-color uppercase tracking-wider">
                Detalle técnico del conector
              </span>
              <CodeBlock
                code={parsedSummary.rawJson}
                language="json"
                filename="resultado-conector.json"
                collapsible
                wrapLines
                defaultCollapsed
              />
            </div>
          )}

          {task.errorMessage && (
            <div className="space-y-2 pt-2">
              <span className="text-xs font-semibold text-rose-600  uppercase tracking-wider flex items-center gap-1.5">
                <AlertTriangle className="size-3.5" /> Error de la operación
              </span>
              <CodeBlock
                code={task.errorMessage}
                language="text"
                filename="Error registrado"
                collapsible={false}
                wrapLines
              />
            </div>
          )}

          {task.executionErrorMessage && task.executionErrorMessage !== task.errorMessage && (
            <div className="space-y-2">
              <span className="text-xs font-semibold text-rose-600  uppercase tracking-wider flex items-center gap-1.5">
                <AlertTriangle className="size-3.5" /> Error del trabajo en cola
              </span>
              <CodeBlock
                code={task.executionErrorMessage}
                language="text"
                filename="Error de ejecución"
                collapsible={false}
                wrapLines
              />
            </div>
          )}
        </LabelAccordion>
      </div>
    </AdaptiveGrid>
  );
};
