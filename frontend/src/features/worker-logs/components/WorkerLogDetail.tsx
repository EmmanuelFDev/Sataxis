import {
  translateJobType,
  translateLogLevel,
  translateQueueName,
} from '@/features/worker-operations/domain/workerOperationPresentation';
import { getWorkerStatusMeta } from '@/features/worker-operations/domain/workerOperationStatus';
import { PolicyReconciliationResult } from '@/features/worker-operations/components/PolicyReconciliationResult';
import { readPolicyReconciliationResult } from '@/features/worker-operations/domain/policyReconciliationResult';
import { CopyButton } from '@/shared/ui/Buttons/CopyButton';
import { CodeBlock } from '@/shared/ui/CodeBlock/CodeBlock';
import { DateCell } from '@/shared/ui/DateCell/DateCell';
import { DetailHeader } from '@/shared/ui/DetailHeader/DetailHeader';
import { KpiStrip, type KpiMetricItem } from '@/shared/ui/KpiStrip';
import { LabelAccordion, LinearPropertyRow } from '@/shared/ui/LabelAccordion/LabelAccordion';
import { Tab } from '@/shared/ui/Tabs/Tabs';
import { DrawerTabs } from '@/shared/ui/Tabs/DrawerTabs';
import { technicalJsonForDisplay } from '@/utils/display';
import { FileCode2, Info, Layers3 } from 'lucide-react';
import { useMemo, useState } from 'react';
import type { WorkerLogRow } from '../domain/workerLog.types';
import {
  functionalMessage,
  hasWorkerLogTechnicalDetails,
  humanizeKey,
  parseDetails,
  translateStatusForLog,
} from '../domain/workerLogPresentation';

export interface WorkerLogDetailProps {
  log: WorkerLogRow | null;
}

export function WorkerLogDetail({ log }: WorkerLogDetailProps) {
  const [activeTab, setActiveTab] = useState<'summary' | 'technical'>('summary');
  const details = useMemo(() => parseDetails(log?.detailsJson ?? ''), [log?.detailsJson]);
  const diagnosticPayload = details.diagnostic.kind === 'structured'
    ? details.diagnostic.payloadJson
    : '';
  const hasPolicyReconciliationResult = useMemo(
    () => Boolean(readPolicyReconciliationResult(diagnosticPayload)),
    [diagnosticPayload],
  );
  const diagnosticMessage = details.diagnostic.kind === 'none' ? '' : details.diagnostic.message;

  const kpis = useMemo<KpiMetricItem[]>(() => log ? [
    {
      id: 'level',
      label: 'TIPO DE REGISTRO',
      value: translateLogLevel(log.level),
    },
    {
      id: 'status',
      label: 'ESTADO DEL TRABAJO',
      value: log.status ? getWorkerStatusMeta(log.status).label : 'No aplica',
    },
  ] : [], [log]);

  if (!log) return null;

  const publicId = log.executionQueueItemId ? String(log.executionQueueItemId) : '';
  const queueLabel = log.queueName ? translateQueueName(log.queueName) : 'Evento general';
  const hasTechnicalDetail = hasWorkerLogTechnicalDetails(log)
    || details.technicalData.length > 0
    || details.diagnostic.kind !== 'none';

  return (
    <div className="flex h-full flex-col bg-background">
      <DetailHeader>
        <DetailHeader.Top>
          <DetailHeader.Identity>
            <DetailHeader.Avatar
              gradient="from-slate-600 via-blue-600 to-indigo-600"
            />
            <DetailHeader.Headings>
              <DetailHeader.Title>
                {queueLabel}
              </DetailHeader.Title>
              <DetailHeader.Subtitle>
                <span className="min-w-0 truncate">
                  {publicId ? (
                    <>
                      ID público: <span className="font-mono">{publicId}</span>
                    </>
                  ) : 'Sin trabajo asociado'}
                  {' · '}
                  <DateCell value={log.timestamp} className="!inline !text-sm !text-secondary-color" />
                </span>
              </DetailHeader.Subtitle>
            </DetailHeader.Headings>
          </DetailHeader.Identity>

          {publicId && (
            <DetailHeader.Actions>
              <CopyButton
                text={publicId}
                label="Copiar ID público"
                copiedLabel="ID público copiado"
                showText={false}
                tooltipText="Copiar ID público del trabajo"
                className="!size-8 !border-transparent !bg-transparent !p-0 hover:!bg-muted/90"
              />
            </DetailHeader.Actions>
          )}
        </DetailHeader.Top>

        <DetailHeader.Kpis>
          <KpiStrip items={kpis} gap="gap-x-6 gap-y-3" />
        </DetailHeader.Kpis>
      </DetailHeader>

      <div className="flex min-h-0 flex-1 flex-col overflow-hidden pb-2">
        <DrawerTabs
          value={activeTab}
          onValueChange={(value) => setActiveTab(value as typeof activeTab)}
          className="mx-0 h-full"
          contentClassName="flex-1 min-h-0 flex flex-col overflow-y-auto"
        >
          <Tab name="summary" label="Información básica" icon={<Layers3 className="size-3.5" />}>
            <div className="space-y-6">
              <LabelAccordion title="Evento" icon={<Info className="size-4" />} defaultOpen>
                <LinearPropertyRow label="Mensaje" alignTop className='max-w-xl'>
                  <span className="whitespace-pre-wrap break-words ">{functionalMessage(log.message)}</span>
                </LinearPropertyRow>
                {details.summary && details.summary !== log.message && (
                  <LinearPropertyRow label="Resumen" alignTop>
                    <span className="whitespace-pre-wrap break-words">{details.summary}</span>
                  </LinearPropertyRow>
                )}
                {details.action && (
                  <LinearPropertyRow label="Acción sugerida" alignTop>
                    <span className="whitespace-pre-wrap break-words">{details.action}</span>
                  </LinearPropertyRow>
                )}
                {details.businessData.map(([key, value]) => (
                  <LinearPropertyRow key={key} label={humanizeKey(key)} alignTop>
                    <span className="whitespace-pre-wrap break-words">{value}</span>
                  </LinearPropertyRow>
                ))}
              </LabelAccordion>

              <LabelAccordion title="Contexto operativo" defaultOpen>
                <LinearPropertyRow label="Fecha y hora"><DateCell value={log.timestamp} /></LinearPropertyRow>
                <LinearPropertyRow label="Cola de trabajo">{log.queueName ? translateQueueName(log.queueName) : 'Sin cola asociada'}</LinearPropertyRow>
                <LinearPropertyRow label="Tipo de trabajo">{log.jobType ? translateJobType(log.jobType) : 'Evento general del servicio'}</LinearPropertyRow>
                <LinearPropertyRow label="Estado">{log.status ? translateStatusForLog(log.status) : 'No aplica'}</LinearPropertyRow>
                <LinearPropertyRow label="ID público del trabajo" alignTop>
                  {publicId ? (
                    <div className="flex items-start gap-2">
                      <span className="break-all font-mono text-xs">{publicId}</span>
                      <CopyButton text={publicId} showText={false} tooltipText="Copiar ID público" className="!border-0 !bg-transparent !p-0.5" />
                    </div>
                  ) : 'Sin trabajo asociado'}
                </LinearPropertyRow>
              </LabelAccordion>
            </div>
          </Tab>

          <Tab name="technical" label="Detalle técnico" icon={<FileCode2 className="size-3.5" />}>
            <div className="space-y-6">
              {!hasTechnicalDetail ? (
                <div className="flex min-h-[180px] items-center justify-center text-sm text-secondary-color">
                  Este evento no registra detalle técnico adicional.
                </div>
              ) : (
                <>
                  <LabelAccordion title="Identificadores y diagnóstico" defaultOpen>
                    {log.correlationId && (
                      <LinearPropertyRow label="ID de correlación" alignTop>
                        <div className="flex items-start gap-2">
                          <span className="break-all font-mono text-xs">{log.correlationId}</span>
                          <CopyButton text={log.correlationId} showText={false} tooltipText="Copiar ID de correlación" className="!border-0 !bg-transparent !p-0.5" />
                        </div>
                      </LinearPropertyRow>
                    )}
                    {details.technicalData.map(([key, value]) => (
                      <LinearPropertyRow key={key} label={humanizeKey(key)} alignTop>
                        <span className="whitespace-pre-wrap break-words font-mono text-xs">{value}</span>
                      </LinearPropertyRow>
                    ))}
                    {diagnosticPayload && hasPolicyReconciliationResult && (
                      <LinearPropertyRow label="Resultado de reconciliación" alignTop>
                        <PolicyReconciliationResult value={diagnosticPayload} />
                      </LinearPropertyRow>
                    )}
                    {diagnosticMessage && !hasPolicyReconciliationResult && (
                      <LinearPropertyRow label="Diagnóstico" alignTop>
                        <span className="whitespace-pre-wrap break-words">{diagnosticMessage}</span>
                      </LinearPropertyRow>
                    )}
                  </LabelAccordion>

                  {log.detailsJson?.trim() && log.detailsJson.trim() !== '{}' && (
                    <LabelAccordion title="Registro técnico original" defaultOpen>
                      <CodeBlock
                        code={technicalJsonForDisplay(log.detailsJson)}
                        language="json"
                        filename="Detalle JSON"
                        wrapLines
                        maxHeight="max-h-[34rem]"
                      />
                    </LabelAccordion>
                  )}
                </>
              )}
            </div>
          </Tab>
        </DrawerTabs>
      </div>
    </div>
  );
}
