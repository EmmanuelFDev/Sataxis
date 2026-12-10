import { Drawer, DrawerContent } from '@/components/ui/drawer';
import { Button } from '@/components/ui/button';
import { Title, Subtitle } from '@/shared/ui/Typography';
import { DateCell } from '@/shared/ui/DateCell/DateCell';
import { X, ExternalLink } from 'lucide-react';
import { Link } from 'react-router-dom';
import { useResourcePermission } from '@/features/auth/AuthContext';
import type { ScheduledQueueItem } from '../domain/scheduledQueue.types';
import {
  scheduleTypeLabel,
  ScheduledStatusPill,
} from '../domain/scheduledJobPresentation';

export interface ScheduledQueueDetailDrawerProps {
  item: ScheduledQueueItem | null;
  open: boolean;
  onClose: () => void;
}

export function ScheduledQueueDetailDrawer({
  item,
  open,
  onClose,
}: ScheduledQueueDetailDrawerProps) {
  const canReadWorker = useResourcePermission('Worker.Read');
  if (!item) return null;

  return (
    <Drawer open={open} onOpenChange={isOpen => { if (!isOpen) onClose(); }} swipeDirection="right">
      <DrawerContent
        style={{ width: '40rem', maxWidth: '94vw' }}
        className="border border-soft rounded-2xl m-2 bg-white shadow-2xl p-0 flex flex-col overflow-hidden outline-none"
      >
        {/* Encabezado */}
        <div className="flex items-start justify-between px-6 py-4 border-b border-soft">
          <div className="flex flex-col gap-1 min-w-0 pr-4">
            <Title size="lg" className="truncate text-primary-color font-bold mt-1">
              {item.name || 'Trabajo del Worker'}
            </Title>
            <Subtitle size="xs" className="text-secondary-color">
              Elemento operativo en cola ({item.module})
            </Subtitle>
          </div>

          <button
            type="button"
            onClick={onClose}
            className="p-1.5 rounded-lg text-secondary-color hover:text-primary-color hover:bg-muted transition-colors cursor-pointer shrink-0"
            aria-label="Cerrar"
          >
            <X className="w-4 h-4" />
          </button>
        </div>

        {/* Contenido scrolleable */}
        <div className="flex-1 min-h-0 p-6 overflow-y-auto sataxis-custom-scrollbar flex flex-col gap-5 text-xs">
          {/* Tarjeta de Último Resultado Completo */}
          <div className="flex flex-col gap-2 rounded-xl bg-muted/30">
            <div className="flex items-center gap-1.5 text-primary-color font-semibold text-xs">
              <span>Resultado de ejecución</span>
            </div>
            <div className="text-xs text-primary-color font-normal whitespace-pre-wrap break-words leading-relaxed rounded-lg">
              {item.lastResultMessage?.trim() ? item.lastResultMessage : 'Sin resultado registrado.'}
            </div>
          </div>

          {/* Tarjeta con Información del Elemento en Cola */}
          <div className="flex flex-col border-t border-soft pt-6 gap-3 bg-muted/20">
            <span className="font-semibold text-primary-color text-xs">
              Información de la tarea
            </span>

            <div className="grid grid-cols-1 sm:grid-cols-2 gap-3.5">
              <div className="flex flex-col gap-0.5">
                <span className="text-[11px] text-secondary-color">Nombre</span>
                <span className="font-medium text-primary-color truncate">
                  {item.name || '-'}
                </span>
              </div>

              <div className="flex flex-col gap-0.5">
                <span className="text-[11px] text-secondary-color">Módulo</span>
                <span className="font-medium text-primary-color">
                  {item.module}
                </span>
              </div>

              <div className="flex flex-col gap-0.5">
                <span className="text-[11px] text-secondary-color">Origen</span>
                <span className="font-mono text-primary-color">
                  {item.source}
                </span>
              </div>

              <div className="flex flex-col gap-0.5">
                <span className="text-[11px] text-secondary-color">Programación</span>
                <span className="font-medium text-primary-color">
                  {scheduleTypeLabel(item.scheduleType)}
                </span>
              </div>

              <div className="flex flex-col items-start gap-0.5">
                <span className="text-[11px] text-secondary-color">Próxima ejecución</span>
                <DateCell value={item.nextRunAt} />
              </div>

              <div className="flex flex-col items-start justify-start gap-0.5">
                <span className="text-[11px] text-secondary-color">Última ejecución</span>
                <DateCell value={item.lastRunAt} />
              </div>

              <div className="flex flex-col gap-0.5">
                <span className="text-[11px] text-secondary-color">Estado en cola</span>
                <div>
                  <ScheduledStatusPill status={item.status} enabled={item.isEnabled} />
                </div>
              </div>

              <div className="flex flex-col gap-0.5">
                <span className="text-[11px] text-secondary-color">Habilitación administrativa</span>
                <span className="font-medium text-primary-color">
                  {item.isEnabled ? 'Habilitado' : 'Pausado / Deshabilitado'}
                </span>
              </div>
            </div>
          </div>
        </div>

        {/* Footer con acciones */}
        <div className="flex items-center justify-between border-t border-soft px-6 py-3 bg-muted/10">
          {canReadWorker && item.source === 'ExecutionQueue' ? (
            <Link
              to="/worker-operations"
              className="inline-flex items-center gap-1.5 px-3 py-1.5 rounded-md text-xs font-medium bg-blue-600 text-white hover:bg-blue-700 transition-colors"
            >
              <ExternalLink className="size-3.5" />
              <span>Abrir monitor de Worker</span>
            </Link>
          ) : (
            <div />
          )}

          <Button
            type="button"
            variant="outline"
            size="sm"
            onClick={onClose}
          >
            Cerrar
          </Button>
        </div>
      </DrawerContent>
    </Drawer>
  );
}

export default ScheduledQueueDetailDrawer;
