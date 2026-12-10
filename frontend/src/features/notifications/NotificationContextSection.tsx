import type { ReactNode } from 'react';
import { ChangeReviewSection } from '@/shared/governed-operations/ChangeReviewSection';
import type { NotificationContext } from './notificationTypes';
import { NotificationEventInformation } from './NotificationEventInformation';
import { ExpandableText } from '@/shared/ui/ExpandableContent/ExpandableContent';
import type { ChangeReviewDisplayField } from '@/shared/governed-operations/ChangeReviewSection';

export function NotificationContextSection({ context, status, eventDate, eventDateLabel, temporalFields = [], executionResult = false, eventTitle }: {
  context: NotificationContext;
  status?: ReactNode;
  eventDate?: ReactNode;
  eventDateLabel?: string;
  temporalFields?: readonly ChangeReviewDisplayField[];
  executionResult?: boolean;
  eventTitle?: string;
}) {
  const scopeCounts = new Map<string, string>();
  if (context.isRequestedScope) {
    for (const [field, label] of [['Cuentas', 'Cuentas'], ['Destinos de sincronización', 'Destinos']] as const) {
      const value = context.changes.find(change => change.field === field)?.afterValue;
      if (value) scopeCounts.set(label, String(value.items.length));
    }
  }
  const remainingEvent = context.event
    ? { ...context.event, facts: context.event.facts.filter(fact => fact.valueType !== 'DateTime'
      && fact.label !== 'Tipo de recurso'
      && scopeCounts.get(fact.label) !== fact.value) }
    : null;
  const resourceFields: ChangeReviewDisplayField[] = (context.event?.facts ?? [])
    .filter(fact => fact.label === 'Tipo de recurso')
    .map(fact => ({ label: fact.label, value: <ExpandableText text={fact.value} label={fact.label} /> }));
  return <div className="flex flex-col gap-3 pt-4">
    <ChangeReviewSection
      context={context}
      showOperation={context.operation !== eventTitle}
      status={status}
      eventDate={eventDate}
      eventDateLabel={eventDateLabel}
      additionalFields={temporalFields}
      afterResourceFields={resourceFields}
      observationsLabel="Información adicional"
      showComparison={!executionResult || context.changes.length > 0 || Boolean(context.requestedEffect)}
      showEmptyReason={!executionResult && !context.isPublicEventSnapshot}
    />
    {remainingEvent && remainingEvent.facts.length > 0 && <NotificationEventInformation
      event={remainingEvent}
      showOperation={false}
      showResource={false}
      showOutcome={false}
      stacked
      className="mt-0 gap-3 pb-4"
    />}
  </div>;
}
