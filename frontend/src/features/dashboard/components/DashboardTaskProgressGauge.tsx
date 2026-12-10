import type { ReactNode } from 'react';
import { TickGaugeCard, type TickGaugeTheme } from '@/shared/ui/Dashboard/TickGaugeCard';
import type { DashboardTaskPipelineData } from '../domain/types/dashboardViewModels';

interface DashboardTaskProgressGaugeProps {
  title: ReactNode;
  data: DashboardTaskPipelineData;
  to: string;
  state?: unknown;
  bgClassName?: string;
  inactiveTickColor?: string;
}

export type TaskProgressGaugeTheme = TickGaugeTheme;

export function getTaskProgressTheme(data?: DashboardTaskPipelineData): TaskProgressGaugeTheme {
  if (data && (data.total === 0 || data.completionPercentage === 0)) {
    return {
      bgClassName: 'bg-zinc-200',
      inactiveTickColor: '#d4d4d8',
    };
  }

  return {
    bgClassName: 'bg-lime-300',
    inactiveTickColor: '#a3e635',
  };
}

/** Vista porcentual reutilizable; no conoce el origen ni coordina otros widgets. */
export function DashboardTaskProgressGauge({
  title,
  data,
  to,
  state,
  bgClassName,
  inactiveTickColor,
}: DashboardTaskProgressGaugeProps) {
  const footerMeta = data.total > 0
    ? `${data.completed} / ${data.total}`
    : 'Sin tareas';

  const defaultTheme = getTaskProgressTheme(data);

  return (
    <TickGaugeCard
      title={title}
      percentage={data.completionPercentage}
      label={data.total > 0 ? 'completadas' : 'sin actividad en el período'}
      footerLabel="Resultado del período"
      footerMeta={footerMeta}
      to={to}
      state={state}
      bgClassName={bgClassName ?? defaultTheme.bgClassName}
      inactiveTickColor={inactiveTickColor ?? defaultTheme.inactiveTickColor}
      className="h-full"
    />
  );
}

export default DashboardTaskProgressGauge;
