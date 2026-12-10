import { PipelineDistributionCard } from '@/shared/ui/Dashboard/PipelineDistributionCard';
import type { DashboardTaskPipelineData } from '../domain/types/dashboardViewModels';

interface DashboardTaskPipelineProps {
  title: string;
  data: DashboardTaskPipelineData;
  to: string;
  state?: unknown;
}

/** Distribución completa de un pipeline; recibe datos agregados y no infiere estados. */
export function DashboardTaskPipeline({ title, data, to, state }: DashboardTaskPipelineProps) {
  return (
    <PipelineDistributionCard
      title={title}
      meta={`${data.total} ${data.total === 1 ? 'tarea' : 'tareas'}`}
      to={to}
      state={state}
      actionLabel="Abrir"
      total={data.total}
      items={[
        { id: 'pending', label: 'Pendientes', value: data.pending, colorClassName: 'bg-zinc-900' },
        { id: 'running', label: 'En ejecución', value: data.running, colorClassName: 'bg-blue-500' },
        { id: 'verifying', label: 'En verificación', value: data.verifying, colorClassName: 'bg-amber-400' },
        { id: 'completed', label: 'Completadas', value: data.completed, colorClassName: 'bg-lime-400' },
        { id: 'failed', label: 'Fallidas', value: data.failed, colorClassName: 'bg-rose-500' },
        {
          id: 'cancelled-or-rejected',
          label: 'Canceladas o rechazadas',
          value: data.cancelledOrRejected,
          colorClassName: 'bg-zinc-300',
        },
      ]}
      barHeight={34}
      gap={6}
      emptyText="Sin tareas en el período seleccionado"
      className="p-3"
    />
  );
}

export default DashboardTaskPipeline;
