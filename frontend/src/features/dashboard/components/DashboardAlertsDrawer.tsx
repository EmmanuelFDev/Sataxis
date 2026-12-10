import { useState, type ComponentType } from 'react';
import { CircleX, ChevronRight, Info, TriangleAlert, X } from 'lucide-react';
import { Link } from 'react-router-dom';
import { Drawer, DrawerContent } from '@/components/ui/drawer';
import { TooltipIconButton } from '@/components/TooltipIconButton';
import { Pill } from '@/shared/ui/Pill/Pill';
import { Tab, Tabs } from '@/shared/ui/Tabs/Tabs';
import { Subtitle, Title } from '@/shared/ui/Typography';
import type { AttentionAlert } from '../domain/types/dashboardViewModels';

interface DashboardAlertsDrawerProps {
  open: boolean;
  onOpenChange: (open: boolean) => void;
  alerts: AttentionAlert[];
  onAction: (alert: AttentionAlert) => void;
}

type AlertFilter = 'all' | 'alerts' | 'errors';

interface AlertGroupDefinition {
  id: Exclude<AlertFilter, 'all'>;
  title: string;
  description: string;
  alerts: AttentionAlert[];
}

const severityPresentation: Record<
  AttentionAlert['severity'],
  { icon: ComponentType<{ className?: string }>; iconClassName: string }
> = {
  danger: { icon: CircleX, iconClassName: 'text-rose-600' },
  warning: { icon: TriangleAlert, iconClassName: 'text-amber-500' },
  info: { icon: Info, iconClassName: 'text-blue-600' },
};

export function DashboardAlertsDrawer({
  open,
  onOpenChange,
  alerts,
  onAction,
}: DashboardAlertsDrawerProps) {
  const [activeFilter, setActiveFilter] = useState<AlertFilter>('all');
  const groups: AlertGroupDefinition[] = [
    {
      id: 'errors',
      title: 'Errores',
      description: 'Incidentes que requieren intervención.',
      alerts: alerts.filter(alert => alert.severity === 'danger'),
    },
    {
      id: 'alerts',
      title: 'Alertas',
      description: 'Advertencias y situaciones para revisar.',
      alerts: alerts.filter(alert => alert.severity !== 'danger'),
    },
  ];

  return (
    <Drawer open={open} onOpenChange={onOpenChange} swipeDirection="right">
      <DrawerContent
        style={{ width: '34rem', maxWidth: '94vw' }}
        className="m-2 flex flex-col overflow-hidden rounded-2xl border border-soft bg-white p-0 shadow-2xl outline-none"
      >
        <header className="flex items-start justify-between p-4 pb-0">
          <div className="flex min-w-0 flex-col">
            <div className="flex items-center gap-2">
              <TriangleAlert className="size-4 text-secondary-color" aria-hidden="true" />
              <Title size="lg">Alertas del tablero</Title>
              {alerts.length > 0 && (
                <Pill variant="slate" size="xs" type="bordered">
                  {alerts.length}
                </Pill>
              )}
            </div>
            <Subtitle size="xs" className="mt-0.5">
              Situaciones actuales del tablero
            </Subtitle>
          </div>
          <TooltipIconButton
            tooltipText="Cerrar alertas"
            onClick={() => onOpenChange(false)}
            className="!size-8 !p-0"
          >
            <X className="size-4" />
          </TooltipIconButton>
        </header>

        <Tabs<AlertFilter>
          value={activeFilter}
          onValueChange={setActiveFilter}
          ariaLabel="Filtrar alertas"
          headerClassName="mb-0 px-4"
          contentClassName="flex flex-col flex-1 min-h-0 overflow-y-auto overflow-x-hidden sataxis-custom-scrollbar"
        >
          <Tab name="all" label="Todas" contentLayout="edge-to-edge">
            <AlertGroups
              groups={groups}
              onAction={onAction}
              emptyMessage="No hay alertas activas."
            />
          </Tab>
          <Tab name="alerts" label="Alertas" contentLayout="edge-to-edge">
            <AlertGroups
              groups={groups.filter(group => group.id === 'alerts')}
              onAction={onAction}
              emptyMessage="No hay alertas activas."
            />
          </Tab>
          <Tab name="errors" label="Errores" contentLayout="edge-to-edge">
            <AlertGroups
              groups={groups.filter(group => group.id === 'errors')}
              onAction={onAction}
              emptyMessage="No hay errores activos."
            />
          </Tab>
        </Tabs>
      </DrawerContent>
    </Drawer>
  );
}

function AlertGroups({
  groups,
  onAction,
  emptyMessage,
}: {
  groups: AlertGroupDefinition[];
  onAction: (alert: AttentionAlert) => void;
  emptyMessage: string;
}) {
  const visibleGroups = groups.filter(group => group.alerts.length > 0);

  if (visibleGroups.length === 0) {
    return (
      <div className="flex my-auto flex-1 min-h-full flex-col items-center justify-center gap-2 px-6 py-12 text-center">
        <TriangleAlert className="size-5 text-placeholder-color" aria-hidden="true" />
        <p className="text-sm font-medium text-primary-color">Todo al día</p>
        <p className="text-xs text-secondary-color">{emptyMessage}</p>
      </div>
    );
  }

  return (
    <div className="flex flex-col pb-3">
      {visibleGroups.map(group => (
        <AlertGroup
          key={group.id}
          group={group}
          onAction={onAction}
        />
      ))}
    </div>
  );
}

function AlertGroup({
  group,
  onAction,
}: {
  group: AlertGroupDefinition;
  onAction: (alert: AttentionAlert) => void;
}) {
  return (
    <section aria-labelledby={`notification-group-${group.id}`}>
      <div className="flex items-end justify-between gap-3 border-b border-soft px-4 pb-2 pt-4">
        <div>
          <h3
            id={`notification-group-${group.id}`}
            className="text-xs font-semibold text-primary-color"
          >
            {group.title}
          </h3>
          <p className="mt-0.5 text-[11px] text-secondary-color">{group.description}</p>
        </div>
        <span className="text-[11px] tabular-nums text-secondary-color">
          {group.alerts.length}
        </span>
      </div>
      <div className="divide-y divide-[var(--border-soft)]">
        {group.alerts.map(alert => (
          <AlertRow
            key={alert.id}
            alert={alert}
            onAction={onAction}
          />
        ))}
      </div>
    </section>
  );
}

function AlertRow({
  alert,
  onAction,
}: {
  alert: AttentionAlert;
  onAction: (alert: AttentionAlert) => void;
}) {
  const presentation = severityPresentation[alert.severity];
  const Icon = presentation.icon;
  const actionContent = (
    <>
      {alert.actionLabel}
      <ChevronRight className="size-3.5" aria-hidden="true" />
    </>
  );

  return (
    <article className="flex gap-3 p-4">
      <Icon
        className={`mt-0.5 size-4 shrink-0 ${presentation.iconClassName}`}
        aria-hidden="true"
      />
      <div className="min-w-0 flex-1">
        <div className="flex items-start gap-2">
          <h4 className="min-w-0 flex-1 text-sm font-semibold leading-5 text-primary-color">
            {alert.title}
          </h4>
        </div>
        <p className="mt-1 text-xs leading-5 text-secondary-color">{alert.description}</p>
        {alert.id === 'connector-errors' ? (
          <button
            type="button"
            onClick={() => onAction(alert)}
            className="mt-2 inline-flex cursor-pointer items-center gap-1 text-xs font-medium text-primary-color hover:underline"
          >
            {actionContent}
          </button>
        ) : (
          <Link
            to={alert.actionTo}
            state={alert.actionState}
            onClick={() => onAction(alert)}
            className="mt-2 inline-flex items-center gap-1 text-xs font-medium text-primary-color hover:underline"
          >
            {actionContent}
          </Link>
        )}
      </div>
    </article>
  );
}
