import { Link } from 'react-router-dom';
import { ExternalLink } from 'lucide-react';
import { notificationResourceNavigation } from './notificationResourceNavigation';
import type { NotificationResourceLink } from './notificationTypes';

export function NotificationResourcesSection({ resources, onNavigate }: {
  resources: NotificationResourceLink[];
  onNavigate: (target: NonNullable<ReturnType<typeof notificationResourceNavigation>>) => void;
}) {
  if (!resources.length) return null;
  return <section className="flex flex-col gap-2 border-t border-soft py-4" aria-label="Recursos relacionados">
    <h3 className="m-0 text-sm font-semibold text-primary-color">Recursos relacionados</h3>
    <nav className="flex flex-col items-start gap-2">
      {resources.map(resource => {
        const target = notificationResourceNavigation(resource);
        return target && <Link key={`${resource.kind}:${resource.id}`} to={target.to} state={target.state}
          className="inline-flex items-center gap-2 text-sm font-medium text-primary-color no-underline hover:underline"
          onClick={event => { event.preventDefault(); onNavigate(target); }}>
          <ExternalLink className="size-4 shrink-0" aria-hidden="true" />Abrir {resource.label}
        </Link>;
      })}
    </nav>
  </section>;
}
