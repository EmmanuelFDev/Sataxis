import { Fragment } from 'react';
import { Link } from 'react-router-dom';
import { ExpandableContent } from '@/shared/ui/ExpandableContent/ExpandableContent';
import { notificationResourceArticle, notificationResourceKindLabel, type notificationResourceNavigation } from './notificationResourceNavigation';
import type { NotificationResourceLink } from './notificationTypes';

type ResourceTarget = NonNullable<ReturnType<typeof notificationResourceNavigation>>;

function resourceNode(resource: string, key: string, target?: ResourceTarget | null,
  onNavigate?: (target: ResourceTarget) => void) {
  return target && onNavigate
    ? <Link key={key} to={target.to} state={target.state}
        className="font-semibold text-primary-color no-underline hover:underline"
        onClick={event => { event.preventDefault(); event.stopPropagation(); onNavigate(target); }}
        onDoubleClick={event => event.stopPropagation()}>{resource}</Link>
    : <strong key={key} className="font-semibold text-primary-color">{resource}</strong>;
}

function highlightedSummary(summary: string, resource: string | null | undefined,
  resourceKind?: NotificationResourceLink['kind'], target?: ResourceTarget | null,
  onNavigate?: (target: ResourceTarget) => void) {
  if (!resource) return summary;
  if (!summary.includes(resource)) {
    const trimmed = summary.trim();
    const separator = /[.!?…]$/.test(trimmed) ? ' ' : '. ';
    const lead = resourceKind
      ? `En ${notificationResourceArticle(resourceKind)} ${notificationResourceKindLabel(resourceKind).toLocaleLowerCase('es')}`
      : 'Recurso';
    return <>{trimmed}{separator}{lead} {resourceNode(resource, 'resource-appended', target, onNavigate)}.</>;
  }
  const content = [];
  let cursor = 0;
  let match = summary.indexOf(resource);
  let key = 0;
  while (match >= 0) {
    content.push(summary.slice(cursor, match));
    content.push(resourceNode(resource, `resource-${key}`, target, onNavigate));
    cursor = match + resource.length;
    match = summary.indexOf(resource, cursor);
    key += 1;
  }
  content.push(summary.slice(cursor));
  return content.map((part, index) => <Fragment key={`part-${index}`}>{part}</Fragment>);
}

export function NotificationProcessSummary({ summary, resource, resourceKind, target, onNavigate, maxLines = 6, className, label = 'resumen del proceso' }: {
  summary: string;
  resource?: string | null;
  resourceKind?: NotificationResourceLink['kind'];
  target?: ResourceTarget | null;
  onNavigate?: (target: ResourceTarget) => void;
  maxLines?: number;
  className?: string;
  label?: string;
}) {
  return <ExpandableContent maxLines={maxLines} resetKey={`${summary}\u0000${resource ?? ''}`} className={className} label={label}>
    <p aria-label={label} className="mb-0 mt-1 break-words text-[13px] font-normal leading-relaxed text-secondary-color">
      {highlightedSummary(summary, resource, resourceKind, target, onNavigate)}
    </p>
  </ExpandableContent>;
}
