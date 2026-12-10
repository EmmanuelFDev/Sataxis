import React, { useState } from 'react';
import { LabelAccordion, LinearPropertyRow } from '@/shared/ui/LabelAccordion/LabelAccordion';
import { DetailPanelError } from '@/shared/ui/SplitLayout/DetailPanelError';
import { DetailPanelLoading } from '@/shared/ui/SplitLayout/DetailPanelLoading';
import { CodeBlock } from '@/shared/ui/CodeBlock/CodeBlock';
import { InlineCallout } from '@/shared/ui/InlineCallout';
import { useDisplayTimeZone } from '@/services/displayTimeZone';
import { formatUtcInSystemTimeZone } from '@/services/systemTimeZone';
import { technicalJsonForDisplay } from '@/utils/display';
import { useAccessChangeTaskEventsQuery } from '../../../hooks/useAccessChangeTaskEventsQuery';
import type { AccessChangeTaskEvent } from '../../../domain/accessChangeTask.types';
import { translateQueueName, translateStatus } from '@/features/worker-operations/domain/workerOperationPresentation';
import {
  AlertCircle,
  AlertTriangle,
  Check,
  Terminal,
  Play,
  Activity,
} from 'lucide-react';

export interface AccessChangeTaskEventsTabProps {
  taskId: string;
}

const INITIAL_VISIBLE_COUNT = 5;

export const AccessChangeTaskEventsTab: React.FC<AccessChangeTaskEventsTabProps> = ({ taskId }) => {
  const [isExpandedAll, setIsExpandedAll] = useState(false);
  const ianaTimeZone = useDisplayTimeZone();

  const {
    events,
    total,
    isLoading,
    isError,
    errorMessage,
  } = useAccessChangeTaskEventsQuery(taskId, 1, 50);

  if (isLoading && events.length === 0) {
    return (
      <div className="min-h-[220px] flex items-center justify-center">
        <DetailPanelLoading message="Cargando eventos de la tarea..." />
      </div>
    );
  }

  if (isError && events.length === 0) {
    return (
      <div className="min-h-[220px] flex items-center justify-center">
        <DetailPanelError
          message={errorMessage || 'No se pudieron cargar los eventos de esta tarea.'}
        />
      </div>
    );
  }

  const hasMore = events.length > INITIAL_VISIBLE_COUNT;
  const visibleEvents = isExpandedAll ? events : events.slice(0, INITIAL_VISIBLE_COUNT);

  return (
    <div className="max-w-4xl space-y-4">
      {isError && (
        <InlineCallout tone="danger" size="sm">
          Ocurrió un error al actualizar los eventos. Se muestra la última información disponible.
        </InlineCallout>
      )}

      <section>
        <div className="mb-2 flex items-center justify-between gap-3">
          <h3 className="text-sm font-semibold text-primary-color">Actividad</h3>
          {hasMore && (
            <button
              type="button"
              onClick={() => setIsExpandedAll(!isExpandedAll)}
              className="cursor-pointer border-0 bg-transparent p-0 text-sm font-normal leading-none text-secondary-color transition-colors hover:text-primary-color focus:outline-none"
            >
              {isExpandedAll ? 'Ver menos' : `Ver todos (${total || events.length})`}
            </button>
          )}
        </div>
        {events.length === 0 ? (
          <p className="py-2 text-sm italic text-secondary-color">
            No se registraron eventos para esta tarea.
          </p>
        ) : (
          <div className="space-y-3 pt-1">
            {visibleEvents.map((ev, index) => (
              <ModelEventListItem
                key={`${ev.id}-${ev.timestamp}-${index}`}
                event={ev}
                ianaTimeZone={ianaTimeZone}
              />
            ))}
          </div>
        )}
      </section>
    </div>
  );
};

function ModelEventListItem({
  event,
  ianaTimeZone,
}: {
  event: AccessChangeTaskEvent;
  ianaTimeZone: string;
}) {
  const hasDetails = Boolean(
    (event.detailsJson &&
      event.detailsJson.trim() !== '' &&
      event.detailsJson.trim() !== '{}') ||
    event.queueName ||
    event.status
  );

  return (
    <div className="text-sm">
      <div className="flex items-start gap-2.5">
        <div className="pt-0.5 shrink-0">
          <ModelEventLevelIcon event={event} />
        </div>

        <div className="flex-1 min-w-0 space-y-1">
          <p className="text-sm text-primary-color leading-snug break-words">
            <span className="font-semibold text-primary-color">
              {event.lockedByWorkerName || 'Sistema'}
            </span>{' '}
            <span className="text-primary-color/90">{event.message}</span>{' '}
            <span className="text-secondary-color font-normal whitespace-nowrap">
              · {formatUtcInSystemTimeZone(event.timestamp, ianaTimeZone)}
            </span>
          </p>

          {hasDetails && (
            <div className="pt-0.5">
              <LabelAccordion title="Detalle técnico" defaultOpen={false}>
                <div className="pt-1.5 space-y-1.5 pl-2 border-l border-soft">
                  {event.queueName && (
                    <LinearPropertyRow label="Cola de origen">
                      <span>{translateQueueName(event.queueName)}</span>
                    </LinearPropertyRow>
                  )}

                  {event.status && (
                    <LinearPropertyRow label="Estado del registro">
                      <span>{translateStatus(event.status)}</span>
                    </LinearPropertyRow>
                  )}

                  {event.detailsJson &&
                    event.detailsJson.trim() !== '' &&
                    event.detailsJson.trim() !== '{}' && (
                      <div className="pt-1">
                        <CodeBlock
                          code={technicalJsonForDisplay(event.detailsJson)}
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

function ModelEventLevelIcon({ event }: { event: AccessChangeTaskEvent }) {
  const level = (event.level || '').toLowerCase();
  const message = (event.message || '').toLowerCase();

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

  if (message.includes('finaliz') || message.includes('correctamente') || message.includes('completad') || message.includes('aprob')) {
    return (
      <div className="w-4 h-4 rounded-full bg-emerald-500/15 text-emerald-600  flex items-center justify-center">
        <Check className="w-2.5 h-2.5 stroke-[2.5]" />
      </div>
    );
  }

  if (message.includes('worker') || message.includes('claim') || message.includes('asignad')) {
    return (
      <div className="w-4 h-4 flex items-center justify-center text-secondary-color">
        <Terminal className="w-3.5 h-3.5 stroke-[1.5]" />
      </div>
    );
  }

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
