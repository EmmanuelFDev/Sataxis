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
import { SystemUserCell } from '@/shared/ui/ReportUserCell/ReportUserCell';
import { useDisplayTimeZone } from '@/services/displayTimeZone';
import { formatUtcInSystemTimeZone } from '@/services/systemTimeZone';
import { technicalJsonForDisplay } from '@/utils/display';
import { formatOperationReasonOrigin } from '@/shared/governed-operations/operationReasonPresentation';
import { useAccessRemediationTaskEventsQuery } from '../../../hooks/useAccessRemediationTaskEventsQuery';
import type { AccessRemediationEvent } from '../../../domain/accessRemediationTask.types';
import {
  AlertCircle,
  AlertTriangle,
  Check,
  Terminal,
  Play,
  Activity,
} from 'lucide-react';

export interface AccessRemediationEventsTabProps {
  taskId: string;
}

const INITIAL_VISIBLE_COUNT = 5;

export const AccessRemediationEventsTab: React.FC<AccessRemediationEventsTabProps> = ({ taskId }) => {
  const [isExpandedAll, setIsExpandedAll] = useState(false);
  const ianaTimeZone = useDisplayTimeZone();

  const {
    events,
    total,
    isLoading,
    isError,
    errorMessage,
  } = useAccessRemediationTaskEventsQuery(taskId, 1, 50);

  if (isLoading && events.length === 0) {
    return (
      <div className="min-h-[220px] flex items-center justify-center">
        <DetailPanelLoading message="Cargando eventos de la operación..." />
      </div>
    );
  }

  if (isError && events.length === 0) {
    return (
      <div className="min-h-[220px] flex items-center justify-center">
        <DetailPanelError
          message={errorMessage || 'No se pudieron cargar los eventos de esta operación.'}
        />
      </div>
    );
  }

  const hasMore = events.length > INITIAL_VISIBLE_COUNT;
  const visibleEvents = isExpandedAll ? events : events.slice(0, INITIAL_VISIBLE_COUNT);

  return (
    <AdaptiveGrid
      cols={{ base: 1, md: 2 }}
      breakpoints={{ md: 660 }}
      gap="gap-x-10 gap-y-6"
      className="items-start"
    >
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
                {isExpandedAll ? 'Ver menos' : `Ver todos (${total || events.length})`}
              </button>
            ) : undefined
          }
        >
          {events.length === 0 ? (
            <p className="text-sm text-secondary-color italic py-2">
              No se registraron eventos para esta operación.
            </p>
          ) : (
            <div className="space-y-3 pt-1">
              {visibleEvents.map((ev, index) => (
                <RemediationEventListItem
                  key={`${ev.id}-${ev.timestamp}-${index}`}
                  event={ev}
                  ianaTimeZone={ianaTimeZone}
                />
              ))}
            </div>
          )}
        </LabelAccordion>
      </div>

      <div className="hidden @[660px]:block" aria-hidden="true" />
    </AdaptiveGrid>
  );
};

function RemediationEventListItem({
  event,
  ianaTimeZone,
}: {
  event: AccessRemediationEvent;
  ianaTimeZone: string;
}) {
  const hasDetails = Boolean(
    (event.details &&
      event.details.trim() !== '' &&
      event.details.trim() !== '{}') ||
    event.eventCode ||
    event.result
  );

  return (
    <div className="text-sm">
      <div className="flex items-start gap-2.5">
        <div className="pt-0.5 shrink-0">
          <RemediationEventLevelIcon event={event} />
        </div>

        <div className="flex-1 min-w-0 space-y-1">
          <SystemUserCell username={event.actor || 'Sistema'} personName={event.actorPersonName}
            accountDisplayName={event.actorAccountDisplayName} />
          <p className="text-sm text-primary-color leading-snug break-words">
            <span className="text-primary-color/90">{event.action}</span>{' '}
            <span className="text-secondary-color font-normal whitespace-nowrap">
              · {formatUtcInSystemTimeZone(event.timestamp, ianaTimeZone)}
            </span>
          </p>

          {event.operationReason !== null && event.operationReason !== undefined && (
            <div className="space-y-1">
              <LinearPropertyRow label="Motivo">
                <span>{event.operationReason.trim() || 'Sin motivo registrado'}</span>
              </LinearPropertyRow>
              <LinearPropertyRow label="Procedencia del Motivo">
                <span>{formatOperationReasonOrigin(event.operationReasonOrigin)}</span>
              </LinearPropertyRow>
              {event.operationReasonAuthor && <LinearPropertyRow label="Autor del Motivo">
                <SystemUserCell username={event.operationReasonAuthor} personName={event.operationReasonAuthorPersonName}
                  accountDisplayName={event.operationReasonAuthorAccountDisplayName} />
              </LinearPropertyRow>}
              {event.operationReasonInitiator && <LinearPropertyRow label="Iniciador">
                <SystemUserCell username={event.operationReasonInitiator} personName={event.operationReasonInitiatorPersonName}
                  accountDisplayName={event.operationReasonInitiatorAccountDisplayName} />
              </LinearPropertyRow>}
            </div>
          )}

          {hasDetails && (
            <div className="pt-0.5">
              <LabelAccordion title="Detalle técnico" defaultOpen={false}>
                <div className="pt-1.5 space-y-1.5 pl-2 border-l border-soft">
                  {event.eventCode && (
                    <LinearPropertyRow label="Código de evento">
                      <span className="font-mono text-[11px] break-all">
                        {event.eventCode}
                      </span>
                    </LinearPropertyRow>
                  )}

                  {event.result && (
                    <LinearPropertyRow label="Resultado">
                      <span>{event.result}</span>
                    </LinearPropertyRow>
                  )}

                  {event.details &&
                    event.details.trim() !== '' &&
                    event.details.trim() !== '{}' && (
                      <div className="pt-1">
                        <CodeBlock
                          code={technicalJsonForDisplay(event.details)}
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

function RemediationEventLevelIcon({ event }: { event: AccessRemediationEvent }) {
  const action = (event.action || '').toLowerCase();
  const result = (event.result || '').toLowerCase();

  if (result.includes('fail') || result.includes('error') || action.includes('fall') || action.includes('error') || action.includes('rechaz')) {
    return (
      <div className="w-4 h-4 flex items-center justify-center text-rose-500">
        <AlertCircle className="w-3.5 h-3.5 stroke-[1.75]" />
      </div>
    );
  }

  if (action.includes('advertencia') || action.includes('paus') || action.includes('reintento') || action.includes('espera')) {
    return (
      <div className="w-4 h-4 flex items-center justify-center text-amber-500">
        <AlertTriangle className="w-3.5 h-3.5 stroke-[1.75]" />
      </div>
    );
  }

  if (action.includes('completad') || action.includes('finaliz') || action.includes('verificad') || action.includes('aprobad') || action.includes('exitos')) {
    return (
      <div className="w-4 h-4 rounded-full bg-emerald-500/15 text-emerald-600  flex items-center justify-center">
        <Check className="w-2.5 h-2.5 stroke-[2.5]" />
      </div>
    );
  }

  if (action.includes('worker') || action.includes('despacho') || action.includes('cola') || action.includes('asignad')) {
    return (
      <div className="w-4 h-4 flex items-center justify-center text-secondary-color">
        <Terminal className="w-3.5 h-3.5 stroke-[1.5]" />
      </div>
    );
  }

  if (action.includes('ejecut') || action.includes('inici') || action.includes('solicit')) {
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
