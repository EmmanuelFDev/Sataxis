import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from '@/components/ui/select';
import type {
  DashboardSeverityItem,
  DashboardTaskPipelineView,
  DashboardTaskProgressData,
} from '../domain/types/dashboardViewModels';
import { DashboardDeviationRiskCard } from './DashboardDeviationRiskCard';
import { DashboardTaskProgressGauge, getTaskProgressTheme } from './DashboardTaskProgressGauge';
import { ACCESS_CHANGE_TASK_TAB_LABELS, accessChangeTasksTabNavigation } from '@/features/access-change-tasks/domain/accessChangeTasksNavigation';

interface DashboardTaskProgressSidebarProps {
  data: DashboardTaskProgressData | null;
  severityItems: DashboardSeverityItem[] | null;
  value: DashboardTaskPipelineView;
  onValueChange: (value: DashboardTaskPipelineView) => void;
  isLoading?: boolean;
}

const VIEW_PRESENTATION = {
  accessOperations: {
    title: 'Avance de tareas de acceso',
    ...accessChangeTasksTabNavigation('access'),
  },
  modelChanges: {
    title: `Avance de ${ACCESS_CHANGE_TASK_TAB_LABELS.model.toLowerCase()}`,
    ...accessChangeTasksTabNavigation('model'),
  },
} as const;

/** Columna controlada del dashboard: selector, gauge y resumen de atención. */
export function DashboardTaskProgressSidebar({
  data,
  severityItems,
  value,
  onValueChange,
  isLoading = false,
}: DashboardTaskProgressSidebarProps) {
  if (isLoading || !data) {
    return (
      <section className="w-full xl:max-w-[300px] flex flex-col gap-3 shrink-0 animate-pulse">
        <div className="h-72 rounded-3xl background-muted" />
        <div className="h-52 rounded-3xl bg-zinc-900" />
      </section>
    );
  }

  const pipeline = data[value];
  const presentation = VIEW_PRESENTATION[value];
  const progressTheme = getTaskProgressTheme(pipeline);

  return (
    <section className="w-full xl:max-w-[300px] flex flex-col gap-3 shrink-0">
      <section className="bg-white p-4 rounded-3xl">
        <DashboardTaskProgressGauge
          title={(
            <Select
              value={value}
              onValueChange={(nextValue) => onValueChange(nextValue as DashboardTaskPipelineView)}
            >
              <SelectTrigger
                aria-label="Mostrar avance de"
                className="!h-auto w-auto max-w-[220px] !border-0 !bg-transparent !p-0 !font-semibold whitespace-normal shadow-none focus-visible:ring-0 [&>span]:text-left [&>span]:whitespace-normal"
              >
                <SelectValue />
              </SelectTrigger>
              <SelectContent>
                <SelectItem value="accessOperations">
                  {VIEW_PRESENTATION.accessOperations.title}
                </SelectItem>
                <SelectItem value="modelChanges">
                  {VIEW_PRESENTATION.modelChanges.title}
                </SelectItem>
              </SelectContent>
            </Select>
          )}
          data={pipeline}
          to={presentation.to}
          state={presentation.state}
          bgClassName={progressTheme.bgClassName}
          inactiveTickColor={progressTheme.inactiveTickColor}
        />
      </section>

      <DashboardDeviationRiskCard items={severityItems} isLoading={isLoading} />
    </section>
  );
}

export default DashboardTaskProgressSidebar;
