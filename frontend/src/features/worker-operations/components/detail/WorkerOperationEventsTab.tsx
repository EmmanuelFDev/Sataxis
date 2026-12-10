import React, { useState } from 'react';
import {
  LabelAccordion,
  LinearPropertyRow,
} from '@/shared/ui/LabelAccordion/LabelAccordion';
import { AdaptiveGrid } from '@/shared/ui/AdaptiveGrid';
import { DetailPanelError } from '@/shared/ui/SplitLayout/DetailPanelError';
import { DetailPanelLoading } from '@/shared/ui/SplitLayout/DetailPanelLoading';
import { CodeBlock } from '@/shared/ui/CodeBlock/CodeBlock';
import { InlineCallout } from '@/shared/ui/InlineCallout';
import { useDisplayTimeZone } from '@/services/displayTimeZone';
import { formatUtcInSystemTimeZone } from '@/services/systemTimeZone';
import { technicalJsonForDisplay } from '@/utils/display';
import { useWorkerOperationLogsQuery } from '../../hooks/useWorkerOperationLogsQuery';
import type { WorkerOperationLog } from '../../domain/workerOperation.types';
import { translateQueueName } from '../../domain/workerOperationPresentation';
import {
  AlertCircle,
  AlertTriangle,
  Check,
  Terminal,
  Play,
  Activity,
} from 'lucide-react';

export interface WorkerOperationEventsTabProps {
  itemId: string;
}

const INITIAL_VISIBLE_COUNT = 5;

export const WorkerOperationEventsTab: React.FC<WorkerOperationEventsTabProps> = ({
  itemId,
}) => {
  const [isExpandedAll, setIsExpandedAll] = useState(false);
  const ianaTimeZone = useDisplayTimeZone();

  const {
    logs,
    total,
    isLoading,
    isError,
    errorMessage,
  } = useWorkerOperationLogsQuery(itemId, 1, 50);

  if (isLoading && logs.length === 0) {
    return (
      <div className="min-h-[220px] flex items-center justify-center">
        <DetailPanelLoading message="Cargando eventos del trabajo..." />
      </div>
    );
  }

  if (isError && logs.length === 0) {
    return (
      <div className="min-h-[220px] flex items-center justify-center">
        <DetailPanelError
          message={errorMessage || 'No se pudieron cargar los eventos de este trabajo.'}
        />
      </div>
    );
  }

  const hasMore = logs.length > INITIAL_VISIBLE_COUNT;
  const visibleLogs = isExpandedAll ? logs : logs.slice(0, INITIAL_VISIBLE_COUNT);

  return (
    <AdaptiveGrid
      cols={{ base: 1, md: 2 }}
      breakpoints={{ md: 660 }}
      gap="gap-x-10 gap-y-6"
      className="items-start"
    >
      {/* Columna Izquierda: Actividad contenida en grilla como el resto de tabs */}
      <div className="space-y-4">
        {isError && (
          <InlineCallout tone="danger" size="sm">
            Ocurrió un error al actualizar los eventos. Se muestra la última información disponible.
          </InlineCallout>
        )}

        <LabelAccordion
          title="Actividad"
          defaultOpen
          action={
            hasMore ? (
              <button
                type="button"
                onClick={() => setIsExpandedAll(!isExpandedAll)}
                className="text-sm font-normal text-secondary-color hover:text-primary-color cursor-pointer transition-colors"
              >
                {isExpandedAll ? 'Ver menos' : `Ver todos (${total || logs.length})`}
              </button>
            ) : undefined
          }
        >
          {logs.length === 0 ? (
            <p className="text-sm text-secondary-color italic py-2">
              No se registraron eventos para este trabajo.
            </p>
          ) : (
            <div className="space-y-3 pt-1">
              {visibleLogs.map((log, index) => (
                <EventListItem
                  key={`${log.executionQueueItemId}-${log.timestamp}-${index}`}
                  log={log}
                  ianaTimeZone={ianaTimeZone}
                />
              ))}
            </div>
          )}
        </LabelAccordion>
      </div>

      {/* Columna Derecha: libre para balancear */}
      <div className="hidden @[660px]:block" aria-hidden="true" />
    </AdaptiveGrid>
  );
};

function EventListItem({
  log,
  ianaTimeZone,
}: {
  log: WorkerOperationLog;
  ianaTimeZone: string;
}) {
  const hasDetails = Boolean(
    (log.detailsJson &&
      log.detailsJson.trim() !== '' &&
      log.detailsJson.trim() !== '{}') ||
    log.correlationId ||
    log.queueName
  );

  return (
    <div className="text-sm">
      <div className="flex items-start gap-2.5">
        <div className="pt-0.5 shrink-0">
          <EventLevelIcon log={log} />
        </div>

        <div className="flex-1 min-w-0 space-y-1">
          <p className="text-sm text-primary-color leading-snug break-words">
            <span className="font-semibold text-primary-color">
              {log.lockedByWorkerName || 'Sistema'}
            </span>{' '}
            <span className="text-primary-color/90">{log.message}</span>{' '}
            <span className="text-secondary-color font-normal whitespace-nowrap">
              · {formatUtcInSystemTimeZone(log.timestamp, ianaTimeZone)}
            </span>
          </p>

          {/* Detalle técnico inline en LabelAccordion sin bordes divisores */}
          {hasDetails && (
            <div className="pt-0.5">
              <LabelAccordion title="Detalle técnico" defaultOpen={false}>
                <div className="pt-1.5 space-y-1.5 pl-2 border-l border-soft">
                  {log.correlationId && (
                    <LinearPropertyRow label="ID de correlación">
                      <span className="font-mono text-[11px] break-all">
                        {log.correlationId}
                      </span>
                    </LinearPropertyRow>
                  )}

                  {log.queueName && (
                    <LinearPropertyRow label="Cola de origen">
                      <span>{translateQueueName(log.queueName)}</span>
                    </LinearPropertyRow>
                  )}

                  {log.detailsJson &&
                    log.detailsJson.trim() !== '' &&
                    log.detailsJson.trim() !== '{}' && (
                      <div className="pt-1">
                        <CodeBlock
                          code={technicalJsonForDisplay(log.detailsJson)}
                          language="json"
                          filename="Detalle JSON"
                          wrapLines
                        />
                      </div>
                    )}
                </div>
              </LabelAccordion>
            </div>
          )}
        </div>
      </div>
    </div>
  );
}

function EventLevelIcon({ log }: { log: WorkerOperationLog }) {
  const level = (log.level || '').toLowerCase();
  const message = (log.message || '').toLowerCase();

  if (level === 'error' || level === 'critical' || message.includes('error') || message.includes('fall')) {
    return (
      <div className="w-4 h-4 flex items-center justify-center text-rose-500">
        <AlertCircle className="w-3.5 h-3.5 stroke-[1.75]" />
      </div>
    );
  }

  if (level === 'warning' || message.includes('advertencia') || message.includes('paus') || message.includes('reintento')) {
    return (
      <div className="w-4 h-4 flex items-center justify-center text-amber-500">
        <AlertTriangle className="w-3.5 h-3.5 stroke-[1.75]" />
      </div>
    );
  }

  // Finalización exitosa
  if (message.includes('finaliz') || message.includes('correctamente') || message.includes('completad')) {
    return (
      <div className="w-4 h-4 rounded-full bg-emerald-500/15 text-emerald-600  flex items-center justify-center">
        <Check className="w-2.5 h-2.5 stroke-[2.5]" />
      </div>
    );
  }

  // Worker toma el trabajo / Claim
  if (message.includes('worker') || message.includes('claim') || message.includes('asignad')) {
    return (
      <div className="w-4 h-4 flex items-center justify-center text-secondary-color">
        <Terminal className="w-3.5 h-3.5 stroke-[1.5]" />
      </div>
    );
  }

  // Inicio / Ejecución / Disparo del comando
  if (message.includes('ejecutar') || message.includes('inici') || message.includes('solicitud') || message.includes('encolad')) {
    return (
      <div className="w-4 h-4 flex items-center justify-center text-secondary-color">
        <Play className="w-3 h-3 stroke-[1.5] fill-secondary-color/20" />
      </div>
    );
  }

  return (
    <div className="w-4 h-4 flex items-center justify-center text-secondary-color">
      <Activity className="w-3.5 h-3.5 stroke-[1.5]" />
    </div>
  );
}
