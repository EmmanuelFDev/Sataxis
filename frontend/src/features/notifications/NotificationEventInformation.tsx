import { useLayoutEffect, useRef, useState, type ReactNode } from 'react';
import { Link } from 'react-router-dom';
import { cn } from '@/lib/utils';
import { DateCell } from '@/shared/ui/DateCell/DateCell';
import { ExpandableTextToggle } from '@/shared/ui/ExpandableTextToggle/ExpandableTextToggle';
import { ExpandableContent, ExpandableText } from '@/shared/ui/ExpandableContent/ExpandableContent';
import type { NotificationEventSummary } from './notificationTypes';
import { notificationResourceArticle, notificationResourceKindLabel, notificationResourceNavigation } from './notificationResourceNavigation';

function lowerFirst(value: string): string {
  if (!value) return value;
  if (value.length > 1 && value[0] === value[0].toUpperCase() && value[1] === value[1].toUpperCase()) return value;
  return value[0].toLowerCase() + value.slice(1);
}

function ensurePeriod(value: string): string {
  const trimmed = value.trim();
  return /[.!?…]$/.test(trimmed) ? trimmed : `${trimmed}.`;
}

const LEADING_PREPOSITION_PATTERN = /^(desde|hasta|para|en|de|por|sin|con|hacia|sobre)\b/i;

const COUNT_FACT_NOUNS: Record<string, { singular: string; plural: string }> = {
  'Asignaciones organizativas': { singular: 'asignación organizativa', plural: 'asignaciones organizativas' },
  'Asignaciones Agile': { singular: 'asignación Agile', plural: 'asignaciones Agile' },
  'Roles adicionales': { singular: 'rol adicional', plural: 'roles adicionales' },
  'Elementos': { singular: 'elemento', plural: 'elementos' },
  'Cuentas': { singular: 'cuenta', plural: 'cuentas' },
  'Destinos': { singular: 'destino', plural: 'destinos' },
  'Filas': { singular: 'fila', plural: 'filas' },
  'Identidades': { singular: 'identidad', plural: 'identidades' },
  'Aplicaciones': { singular: 'aplicación', plural: 'aplicaciones' },
  'Plataformas técnicas': { singular: 'plataforma técnica', plural: 'plataformas técnicas' },
};

function isCountFactLabel(label: string): boolean {
  return Object.prototype.hasOwnProperty.call(COUNT_FACT_NOUNS, label);
}

export function isRelevantNotificationFact(fact: { label: string; value: string; valueType?: string }): boolean {
  const trimmed = fact.value?.trim() ?? '';
  if (!trimmed) return false;
  if (fact.valueType === 'DateTime') return true;
  return !/^0+$/.test(trimmed);
}

function naturalFactPhrase(
  label: string,
  rawValue: string,
  valueNode: ReactNode,
  capitalizeFirst: boolean,
  omitConPrefix = false,
): ReactNode {
  const cap = (text: string) => capitalizeFirst ? text[0].toUpperCase() + text.slice(1) : text;
  const countNoun = COUNT_FACT_NOUNS[label];
  if (countNoun) {
    const noun = Number(rawValue.trim()) === 1 ? countNoun.singular : countNoun.plural;
    return omitConPrefix ? <>{valueNode} {noun}</> : <>{cap('con')} {valueNode} {noun}</>;
  }
  switch (label) {
    case 'Desde':
    case 'Asignación desde':
      return <>{cap('desde')} {valueNode}</>;
    case 'Hasta':
      return <>{cap('hasta')} {valueNode}</>;
    case 'Retorno previsto':
      return <>{cap('con retorno previsto el')} {valueNode}</>;
    case 'Vencimiento':
      return <>{cap('con vencimiento el')} {valueNode}</>;
    case 'Estado propuesto': return <>{cap('para pasar a')} {valueNode}</>;
    case 'Nombre propuesto': return <>{cap('para renombrar a')} {valueNode}</>;
    case 'Versión propuesta': return <>{cap('versión')} {valueNode}</>;
    case 'Destino': return <>{cap('hacia')} {valueNode}</>;
    case 'Cuenta': return <>{cap('para la cuenta')} {valueNode}</>;
    case 'Acceso': return <>{cap('con acceso')} {valueNode}</>;
    case 'Aplicación': return <>{cap('en la aplicación')} {valueNode}</>;
    case 'Identidad': return <>{cap('de')} {valueNode}</>;
    case 'Titular': return <>{cap('con titular')} {valueNode}</>;
    case 'Conector': return <>{cap('en el conector')} {valueNode}</>;
    case 'Unidad/Posición': return <>{cap('en')} {valueNode}</>;
    case 'Rol Laboral': return <>{cap('con rol laboral')} {valueNode}</>;
    case 'Rol Agile': return <>{cap('con rol Agile')} {valueNode}</>;
    case 'Posición': return <>{cap('en la posición')} {valueNode}</>;
    case 'Tribe': return <>{cap('en la tribe')} {valueNode}</>;
    case 'Squad': return <>{cap('en el squad')} {valueNode}</>;
    case 'Chapter': return <>{cap('en el chapter')} {valueNode}</>;
    case 'Guild': return <>{cap('en la guild')} {valueNode}</>;
    case 'Ejecución': return <>{cap('en la ejecución')} {valueNode}</>;
    case 'Captura': return <>{cap('en la captura')} {valueNode}</>;
    case 'Fecha solicitada': return <>{cap('para')} {valueNode}</>;
    case 'Vigencia': return <>{cap('con vigencia')} {valueNode}</>;
    case 'Tipo': return <>{cap('de tipo')} {valueNode}</>;
    case 'Alcance': return <>{cap('con alcance')} {valueNode}</>;
    case 'Modalidad': return <>{cap('en modalidad')} {valueNode}</>;
    default: {
      const normalized = lowerFirst(label);
      if (LEADING_PREPOSITION_PATTERN.test(normalized)) {
        return <>{capitalizeFirst ? label : normalized} {valueNode}</>;
      }
      return <>{capitalizeFirst ? label : `con ${normalized}`} {valueNode}</>;
    }
  }
}

function EventField({ label, children, stacked = false }: { label: string; children: ReactNode; stacked?: boolean }) {
  return <div className={stacked
    ? 'flex min-w-0 flex-col gap-0.5 text-sm leading-relaxed'
    : 'flex min-w-0 flex-wrap items-baseline gap-x-1 text-sm leading-relaxed'}>
    <span className="shrink-0 font-medium text-secondary-color">{label}{stacked ? '' : ':'}</span>
    {children}
  </div>;
}

export function NotificationEventInformation({ event, title, showOperation = true, showResource = true, showOutcome = true, showFacts = true, compact = false, stacked = false, natural = false, subjectPrefix, maxCollapsedLines, className, onNavigate }: {
  event: NotificationEventSummary;
  showOperation?: boolean;
  showResource?: boolean;
  showOutcome?: boolean;
  showFacts?: boolean;
  compact?: boolean;
  stacked?: boolean;
  natural?: boolean;
  subjectPrefix?: string;
  maxCollapsedLines?: number;
  className?: string;
  onNavigate?: (target: NonNullable<ReturnType<typeof notificationResourceNavigation>>) => void;
  title?: string;
}) {
  const target = event.primaryResource ? notificationResourceNavigation(event.primaryResource) : null;
  const resourceLabel = event.primaryResource ? notificationResourceKindLabel(event.primaryResource.kind) : 'Recurso';
  const contentRef = useRef<HTMLDivElement>(null);
  const [expanded, setExpanded] = useState(false);
  const [hasOverflow, setHasOverflow] = useState(false);
  useLayoutEffect(() => {
    const element = contentRef.current;
    if (!element || !maxCollapsedLines || expanded) return;
    const updateOverflow = () => setHasOverflow(element.scrollHeight > element.clientHeight + 1);
    updateOverflow();
    if (typeof ResizeObserver === 'undefined') return;
    const observer = new ResizeObserver(updateOverflow);
    observer.observe(element);
    return () => observer.disconnect();
  }, [event, expanded, maxCollapsedLines]);

  const resourceNode = event.resource ? (
    target && onNavigate ? (
      <Link
        to={target.to}
        state={target.state}
        className="min-w-0 break-words font-semibold text-primary-color no-underline hover:underline"
        onClick={click => { click.preventDefault(); click.stopPropagation(); onNavigate(target); }}
        onDoubleClick={click => click.stopPropagation()}
      >
        {event.resource}
      </Link>
    ) : (
      <span className="min-w-0 break-words font-semibold text-primary-color">{event.resource}</span>
    )
  ) : null;

  if (natural) {
    const article = event.primaryResource ? notificationResourceArticle(event.primaryResource.kind) : 'el';
    const hasOperation = showOperation && Boolean(event.operation) && event.operation !== title;
    const hasResource = showResource && Boolean(resourceNode)
      && (!title?.toLocaleLowerCase('es').includes(event.resource.toLocaleLowerCase('es')) || Boolean(target && onNavigate));
    const normalizedOp = event.operation?.toLowerCase() ?? '';
    const normalizedTitle = title?.toLowerCase() ?? '';
    const opIncludesResourceKind = hasOperation && normalizedOp.includes(resourceLabel.toLowerCase());
    const statusImplied = normalizedOp.includes('desactivar')
      || normalizedOp.includes('activar')
      || normalizedTitle.includes('desactivaci')
      || normalizedTitle.includes('activaci');
    const visibleFacts = showFacts ? event.facts.filter(isRelevantNotificationFact).filter(fact => !(fact.label === 'Estado propuesto' && statusImplied)
      && (fact.label !== 'Tipo de recurso' || !title?.toLocaleLowerCase('es').includes(fact.value.toLocaleLowerCase('es')))) : [];
    const hasFacts = visibleFacts.length > 0;
    const outcomeText = event.outcome?.trim() ?? '';
    const outcomeRedundantWithTitle = Boolean(outcomeText && normalizedTitle.includes(outcomeText.toLowerCase()));
    const hasOutcome = showOutcome && Boolean(outcomeText) && !outcomeRedundantWithTitle;
    if (!hasOperation && !hasResource && !hasFacts && !hasOutcome) return null;

    const hasSubject = hasOperation || hasResource;
    const factNodes = visibleFacts.map((fact, index) => {
      const valueNode = fact.valueType === 'DateTime'
        ? <DateCell value={fact.value} className="inline !whitespace-normal !break-words !overflow-visible font-semibold text-primary-color" />
        : <span className="font-semibold text-primary-color">{fact.value}</span>;
      const prevLabel = index > 0 ? visibleFacts[index - 1].label : null;
      const isDateRangePair = fact.label === 'Hasta' && (prevLabel === 'Desde' || prevLabel === 'Asignación desde');
      const omitConPrefix = Boolean(prevLabel && isCountFactLabel(prevLabel) && isCountFactLabel(fact.label));
      const joiner = index === 0
        ? null
        : isDateRangePair
          ? ' '
          : index === visibleFacts.length - 1 ? ' y ' : ', ';
      return (
        <span key={`fact-${fact.label}`}>
          {joiner}
          {naturalFactPhrase(fact.label, fact.value, valueNode, index === 0 && !hasSubject, omitConPrefix)}
        </span>
      );
    });

    const outcomeAsSeparateSentence = outcomeText.includes(';') || outcomeText.includes('.');

    const naturalContent = (
      <p
        className={cn('mb-0 mt-1 break-words text-[13px] font-normal leading-relaxed text-secondary-color', className)}
        aria-label="Datos del evento"
      >
        {hasOperation && hasResource && (
          opIncludesResourceKind ? (
            <>
              {subjectPrefix && `${subjectPrefix} `}
              <span className="font-semibold text-primary-color">{event.operation}</span> sobre {resourceNode}
            </>
          ) : (
            <>
              {subjectPrefix && `${subjectPrefix} `}
              <span className="font-semibold text-primary-color">{event.operation}</span> en {article} {resourceLabel.toLowerCase()} {resourceNode}
            </>
          )
        )}
        {hasOperation && !hasResource && (
          <>
            {subjectPrefix && `${subjectPrefix} `}
            <span className="font-semibold text-primary-color">{event.operation}</span>
          </>
        )}
        {!hasOperation && hasResource && (
          subjectPrefix
            ? <>{subjectPrefix} {article} {resourceLabel.toLowerCase()} {resourceNode}</>
            : <>En {article} {resourceLabel.toLowerCase()} {resourceNode}</>
        )}
        {hasFacts && (
          <>
            {hasSubject ? ' ' : null}
            {factNodes}
          </>
        )}
        {hasOutcome && (
          hasSubject || hasFacts
            ? outcomeAsSeparateSentence
              ? <>. {ensurePeriod(outcomeText)}</>
              : <>, {ensurePeriod(lowerFirst(outcomeText))}</>
            : ensurePeriod(outcomeText)
        )}
        {!hasOutcome && (hasSubject || hasFacts) && '.'}
      </p>
    );
    return maxCollapsedLines ? <ExpandableContent maxLines={maxCollapsedLines} resetKey={title ?? event.operation}
      label="datos del evento">{naturalContent}</ExpandableContent> : naturalContent;
  }
  const structuredFacts = showFacts
    ? event.facts.filter(isRelevantNotificationFact)
      .filter(fact => fact.label !== 'Tipo de recurso' || !title?.toLocaleLowerCase('es').includes(fact.value.toLocaleLowerCase('es')))
    : [];
  const hasStructuredContent = (showOperation && Boolean(event.operation && event.operation !== title))
    || (showResource && Boolean(event.resource)
      && (!title?.toLocaleLowerCase('es').includes(event.resource.toLocaleLowerCase('es')) || Boolean(target && onNavigate)))
    || structuredFacts.length > 0
    || (showOutcome && Boolean(event.outcome));
  if (!hasStructuredContent) return null;

  const content = <>
    {showOperation && event.operation && event.operation !== title && <EventField label="Operación" stacked={stacked}><span className="min-w-0 break-words text-primary-color">{event.operation}</span></EventField>}
    {showResource && event.resource && (!title?.toLocaleLowerCase('es').includes(event.resource.toLocaleLowerCase('es')) || Boolean(target && onNavigate)) && <EventField label={resourceLabel} stacked={stacked}>{target && onNavigate ? <Link to={target.to} state={target.state}
      className="min-w-0 break-words text-sm font-medium text-primary-color no-underline hover:underline"
      onClick={click => { click.preventDefault(); click.stopPropagation(); onNavigate(target); }}
      onDoubleClick={click => click.stopPropagation()}>{event.resource}</Link>
      : <span className="min-w-0 break-words font-medium text-primary-color">{event.resource}</span>}</EventField>}
    {structuredFacts
      .slice().sort((left, right) => Number(left.label === 'Ejecución') - Number(right.label === 'Ejecución'))
      .map(fact => <EventField key={fact.label} label={fact.label} stacked={stacked}>
      {fact.valueType === 'DateTime'
        ? <DateCell value={fact.value} className="!whitespace-normal !break-words !overflow-visible" />
        : maxCollapsedLines ? <span className="min-w-0 break-words text-sm text-primary-color">{fact.value}</span>
          : <ExpandableText text={fact.value} label={fact.label} />}
    </EventField>)}
    {showOutcome && event.outcome && <EventField label="Resultado" stacked={stacked}><span className="min-w-0 break-words text-primary-color">{event.outcome}</span></EventField>}
  </>;
  const spacing = compact ? 'gap-0.5' : 'gap-1';
  if (!maxCollapsedLines) return <div className={cn(`${compact ? 'mt-0' : 'mt-1.5'} ${spacing} flex min-w-0 flex-col text-sm text-secondary-color`, className)} aria-label="Datos del evento">
    {content}
  </div>;
  return <div className={cn(`${compact ? 'mt-0' : 'mt-1.5'} flex min-w-0 flex-col text-sm text-secondary-color`, className)} aria-label="Datos del evento">
    <div
      ref={contentRef}
      className={`${spacing} flex min-w-0 flex-col ${expanded ? 'overflow-visible' : 'overflow-hidden'}`}
      style={expanded ? undefined : { maxHeight: `${maxCollapsedLines * 1.5}rem` }}
    >
      {content}
    </div>
    {(expanded || hasOverflow) && <ExpandableTextToggle
      expanded={expanded}
      label="datos del evento"
      onToggle={() => setExpanded(value => !value)}
      className="mt-1 w-fit"
    />}
  </div>;
}
