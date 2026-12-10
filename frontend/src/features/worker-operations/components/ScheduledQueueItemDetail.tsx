import { Link } from 'react-router-dom';
import { ExternalLink } from 'lucide-react';
import { DetailPanel } from '@/shared/ui/SplitLayout/DetailPanel';
import { useDisplayTimeZone } from '@/services/displayTimeZone';
import { useResourcePermission } from '@/features/auth/AuthContext';
import type { ScheduledQueueItem } from '../domain/scheduledQueue.types';
import { formatDateTime, scheduleTypeLabel } from '../domain/scheduledJobPresentation';

export interface ScheduledQueueItemDetailProps {
  item: ScheduledQueueItem;
  onClose?: () => void;
}

export function ScheduledQueueItemDetail({ item, onClose }: ScheduledQueueItemDetailProps) {
  const displayTimeZone = useDisplayTimeZone();
  const canReadWorker = useResourcePermission('Worker.Read');

  return (
    <DetailPanel>
      <DetailPanel.Header>
        <DetailPanel.Title>{item.name || 'Trabajo del Worker'}</DetailPanel.Title>
        <DetailPanel.Subtitle>
          Elemento operativo activo en la cola del Worker ({item.module})
        </DetailPanel.Subtitle>
      </DetailPanel.Header>

      <DetailPanel.Body>
        <div className="flex flex-col gap-4 py-2 text-sm">
          <div className="grid grid-cols-1 md:grid-cols-2 gap-4">
            <div className="flex flex-col gap-1 p-3 rounded-md bg-background-muted border border-color">
              <span className="text-xs font-semibold text-secondary-color">Origen</span>
              <span className="text-primary-color font-medium">{item.source}</span>
            </div>

            <div className="flex flex-col gap-1 p-3 rounded-md bg-background-muted border border-color">
              <span className="text-xs font-semibold text-secondary-color">Estado en cola</span>
              <span className="text-primary-color font-medium">{item.queueState}</span>
            </div>

            <div className="flex flex-col gap-1 p-3 rounded-md bg-background-muted border border-color">
              <span className="text-xs font-semibold text-secondary-color">Programación</span>
              <span className="text-primary-color">{scheduleTypeLabel(item.scheduleType)}</span>
            </div>

            <div className="flex flex-col gap-1 p-3 rounded-md bg-background-muted border border-color">
              <span className="text-xs font-semibold text-secondary-color">Estado técnico</span>
              <span className="text-primary-color">{item.status}</span>
            </div>

            <div className="flex flex-col gap-1 p-3 rounded-md bg-background-muted border border-color">
              <span className="text-xs font-semibold text-secondary-color">Próxima ejecución</span>
              <span className="text-primary-color">{formatDateTime(item.nextRunAt, displayTimeZone)}</span>
            </div>

            <div className="flex flex-col gap-1 p-3 rounded-md bg-background-muted border border-color">
              <span className="text-xs font-semibold text-secondary-color">Última ejecución</span>
              <span className="text-primary-color">{formatDateTime(item.lastRunAt, displayTimeZone)}</span>
            </div>
          </div>

          <div className="flex flex-col gap-1 p-3 rounded-md bg-background-muted border border-color">
            <span className="text-xs font-semibold text-secondary-color">Último resultado</span>
            <span className="text-primary-color whitespace-pre-wrap font-mono text-xs">
              {item.lastResultMessage || '-'}
            </span>
          </div>

          {canReadWorker && <div className="pt-2 flex items-center justify-between">
            <Link
              to="/worker-operations"
              className="inline-flex items-center gap-1.5 px-3 py-1.5 rounded-md text-sm font-medium bg-blue-600 text-white hover:bg-blue-700 transition-colors"
            >
              <ExternalLink className="size-4" />
              <span>Abrir monitor de Worker</span>
            </Link>
          </div>}
        </div>
      </DetailPanel.Body>

      <DetailPanel.Footer
        onCancel={onClose}
        cancelLabel="Cerrar"
        showSave={false}
      />
    </DetailPanel>
  );
}
