import { useResourcePermission } from '@/features/auth/AuthContext';
import { IconBadge } from '@/components/svgIcon/svgIcon';
import { PageContainer } from '@/shared/ui/PageContainer/PageContainer';
import { PageHeader } from '@/shared/ui/PageHeader/PageHeader';
import { WORKER_LOGS_LABEL } from '@/shared/constants/workerNavigationLabels';
import { ScrollText } from 'lucide-react';
import { WorkerLogsCatalog } from '../components/WorkerLogsCatalog';
import type { PageSizeProps } from '@/shared/pagination';

export function WorkerLogsPage({ pageSize = 20 }: PageSizeProps) {
  const canReadWorker = useResourcePermission('Worker.Read');
  const canReadLogs = useResourcePermission('Worker.ReadLogs');
  if (!canReadWorker || !canReadLogs) return <PageContainer><p role="status">No tenés permiso para consultar los registros del Worker.</p></PageContainer>;
  return (
    <PageContainer className="flex h-full min-h-0 flex-1 flex-col gap-2">
      <PageHeader
        BorderBottom={false}
        title={WORKER_LOGS_LABEL}
        description="Eventos técnicos y de auditoría generados por los trabajos y las instancias del Worker."
        icon={
          <IconBadge
            icon={<ScrollText size={20} />}
            textColor="text-[#5088f6] h-[32px] w-[32px] p-[1px]"
            bgColor="bg-[#e4eafd]"
            className="shrink-0 rounded-lg"
          />
        }
      />
      <WorkerLogsCatalog initialPageSize={pageSize} />
    </PageContainer>
  );
}
