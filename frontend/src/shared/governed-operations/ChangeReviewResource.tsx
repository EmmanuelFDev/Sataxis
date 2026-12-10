import { Fragment, type ReactNode } from 'react';
import { Link } from 'react-router-dom';
import { notificationResourceKindLabel, notificationResourceNavigation } from '@/features/notifications/notificationResourceNavigation';
import { CellTextStack } from '@/shared/ui/CellTextStack/CellTextStack';
import { LinearPropertyRow } from '@/shared/ui/LabelAccordion/LabelAccordion';
import type { ChangeReviewContext, ChangeReviewResourcePart } from './changeReview';

export type ChangeReviewResourceNavigation = NonNullable<ReturnType<typeof notificationResourceNavigation>>;

export function ChangeReviewResourceValue({ context, linked = true, fallback = '—', onNavigate }: {
  context?: ChangeReviewContext | null;
  linked?: boolean;
  fallback?: ReactNode;
  onNavigate?: (target: ChangeReviewResourceNavigation) => void;
}) {
  if (!context?.resource && !context?.resourceParts?.length) return <>{fallback}</>;
  const parts: readonly ChangeReviewResourcePart[] = context.resourceParts?.length ? context.resourceParts : [{
    resourceType: context.resourceType || (context.primaryResource ? notificationResourceKindLabel(context.primaryResource.kind) : ''),
    resource: context.resource,
    link: context.primaryResource ?? null,
  }];
  return <>{parts.map((part, index) => {
    const label = part.resourceType ? `${part.resourceType}: ${part.resource}` : part.resource;
    const target = linked && part.link ? notificationResourceNavigation(part.link) : null;
    return <Fragment key={`${part.resourceType}:${index}`}>
      {index > 0 && ' · '}
      {target
        ? <Link to={target.to} state={target.state} className="break-words hover:underline"
            onClick={event => {
              event.stopPropagation();
              if (onNavigate) { event.preventDefault(); onNavigate(target); }
            }}>{label}</Link>
        : <span className="break-words">{label}</span>}
    </Fragment>;
  })}</>;
}

export function ChangeReviewResource({ context, linked = true, layout = 'linear' }: {
  context?: ChangeReviewContext | null;
  linked?: boolean;
  layout?: 'linear' | 'stacked';
}) {
  if (!context?.resource && !context?.resourceParts?.length) return null;
  if (layout === 'stacked') return <CellTextStack
    primary="Entidad principal"
    secondary={<ChangeReviewResourceValue context={context} linked={linked} />}
    wrap
    primaryClassName="text-sm font-medium text-secondary-color"
    secondaryClassName="text-sm text-primary-color font-normal"
  />;
  return <LinearPropertyRow label="Entidad principal">
    <ChangeReviewResourceValue context={context} linked={linked} />
  </LinearPropertyRow>;
}
