import { useResourcePermission } from '@/features/auth/AuthContext';
import { useEffect, useRef } from 'react';
import { PageContainer } from '@/shared/ui/PageContainer/PageContainer';
import { PageHeader } from '@/shared/ui/PageHeader/PageHeader';
import { Tab, Tabs } from '@/shared/ui/Tabs/Tabs';
import { useToastNotification } from '@/shared/hooks/useToastNotification';
import { RememberedViewStateScope } from '@/shared/hooks/useRememberedViewState';
import { useScheduledQueueControl } from '../hooks/useScheduledQueueControl';
import { useScheduledProcessesRouteSelection } from '../hooks/useScheduledProcessesRouteSelection';
import { ScheduledJobsCatalog } from '../components/ScheduledJobsCatalog';
import { ScheduledQueueCatalog } from '../components/ScheduledQueueCatalog';
import { UserCardIconBadge } from '@/components/svgIcon/svgIcon';
import { CalendarCheck } from 'lucide-react';
import type { PageSizeProps } from '@/shared/pagination';

export function ScheduledProcessesPage({ pageSize = 20 }: PageSizeProps) {
  const canRead = useResourcePermission('ScheduledJob.Read');
  if (!canRead) return <PageContainer><p role="status">No tenés permiso para consultar Procesos programados.</p></PageContainer>;
  return <ScheduledProcessesContent pageSize={pageSize} />;
}

function ScheduledProcessesContent({ pageSize }: Required<PageSizeProps>) {
  const navigation = useScheduledProcessesRouteSelection();
  const queueControl = useScheduledQueueControl();
  const { notifyWarning } = useToastNotification();
  const notifiedPausedRef = useRef(false);

  useEffect(() => {
    if (queueControl.isPaused && !notifiedPausedRef.current) {
      notifiedPausedRef.current = true;
      notifyWarning(
        'La cola termina lo que esté en ejecución y no toma nuevas tareas hasta reactivar.',
      );
    } else if (!queueControl.isPaused) {
      notifiedPausedRef.current = false;
    }
  }, [queueControl.isPaused, notifyWarning]);

  return (
    <RememberedViewStateScope>
      <PageContainer>
        <PageHeader
          BorderBottom={false}
          icon={(
            <UserCardIconBadge
              icon={<CalendarCheck size={20} />}
              textColor="text-[#5088f6] h-[32px] w-[32px] p-[1px]"
              bgColor="bg-[#e4eafd]"
            />
          )}
          title="Procesos programados"
          description="Administración de ejecuciones planificadas y estado de la cola de trabajo del Worker."
        />

        <Tabs
          value={navigation.activeTab}
          tabClassName='mb-0'
          headerClassName='mb-3'
          className='px-1'
          onValueChange={value => navigation.selectTab(value === 'queue' ? 'queue' : 'scheduled')}
        >
          <Tab name="scheduled" label="Procesos programados">
            <ScheduledJobsCatalog
              initialPageSize={pageSize}
              queuePaused={queueControl.isPaused}
              selection={navigation.selection?.kind === 'job' ? navigation.selection : null}
              onSelectJob={navigation.selectScheduledJob}
              onClearSelection={navigation.clearSelection}
            />
          </Tab>

          <Tab name="queue" label="Cola operativa">
            <ScheduledQueueCatalog
              initialPageSize={pageSize}
              queuePaused={queueControl.isPaused}
              selection={navigation.selection?.kind === 'queue' ? navigation.selection : null}
              onSelectQueueItem={navigation.selectQueueItem}
              onClearSelection={navigation.clearSelection}
            />
          </Tab>
        </Tabs>
      </PageContainer>
    </RememberedViewStateScope>
  );
}
