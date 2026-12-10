import { Drawer, DrawerContent } from '@/components/ui/drawer';
import { OperationalAlerts } from '@/shared/ui/OperationalAlerts';
import { Button } from '@/components/ui/button';
import { Title, Subtitle } from '@/shared/ui/Typography';
import { DateCell } from '@/shared/ui/DateCell/DateCell';
import { X, ScrollText } from 'lucide-react';
import type { EntityId } from '@/shared/entityId';
import type { ScheduledJob } from '../domain/scheduledJob.types';
import {
  definitionFor,
  jobTypeLabel,
  scheduleLabel,
  ScheduledStatusPill,
} from '../domain/scheduledJobPresentation';

export interface ScheduledJobDetailDrawerProps {
  job: ScheduledJob | null;
  open: boolean;
  onClose: () => void;
  onOpenHistory?: (job: { id: EntityId; name: string }) => void;
}

export function ScheduledJobDetailDrawer({
  job,
  open,
  onClose,
  onOpenHistory,
}: ScheduledJobDetailDrawerProps) {
  if (!job) return null;

  const definition = definitionFor(job);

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
              {job.name || definition.nombre}
            </Title>

            <Subtitle size="xs" className="text-secondary-color">
              {definition.descripcion}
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
        <div className="flex-1 min-h-0 p-6 overflow-y-auto sataxis-custom-scrollbar flex flex-col gap-5  text-sm">
          <OperationalAlerts
            governedOperations={job.governedOperations ?? []}
            pendingOperations={job.pendingOperations}
          />
          {/* Tarjeta de Último Resultado Completo */}
          <div className="flex flex-col gap-2 rounded-xl  bg-muted/30">
            <div className="flex items-center gap-1.5 text-primary-color font-semibold  text-sm">
              <span>Último resultado de ejecución</span>
            </div>
            <div className=" text-sm text-primary-color font-normal whitespace-pre-wrap break-words leading-relaxed rounded-lg ">
              {job.lastResultMessage?.trim() ? job.lastResultMessage : 'Sin resultado registrado de la última ejecución.'}
            </div>
          </div>

          {/* Tarjeta con Toda la Data del Proceso */}
          <div className="flex flex-col border-t border-soft pt-6  gap-3 bg-muted/20">
            <span className="font-semibold text-primary-color  text-sm">
              Información del proceso programado
            </span>

            <div className="grid grid-cols-1 sm:grid-cols-2 gap-3.5">
              <div className="flex flex-col gap-0.5">
                <span className=" text-sm text-secondary-color">Nombre</span>
                <span className="font-medium text-primary-color truncate">
                  {job.name || '-'}
                </span>
              </div>

              <div className="flex flex-col gap-0.5">
                <span className=" text-sm text-secondary-color">Módulo</span>
                <span className="font-medium text-primary-color">
                  {definition.modulo}
                </span>
              </div>

              <div className="flex flex-col gap-0.5">
                <span className=" text-sm text-secondary-color">Tipo de tarea</span>
                <span className="font-medium text-primary-color">
                  {jobTypeLabel(job.jobType)}
                </span>
              </div>

              <div className="flex flex-col gap-0.5">
                <span className=" text-sm text-secondary-color">Programación</span>
                <span className="font-medium text-primary-color">
                  {scheduleLabel(job)}
                </span>
              </div>

              <div className="flex flex-col items-start gap-0.5">
                <span className=" text-sm text-secondary-color">Próxima ejecución</span>
                <DateCell value={job.nextRunAt} />
              </div>

              <div className="flex flex-col items-start justify-start gap-0.5">
                <span className=" text-sm text-secondary-color">Última ejecución</span>
                <DateCell value={job.lastRunAt} />
              </div>

              <div className="flex flex-col gap-0.5">
                <span className=" text-sm text-secondary-color">Estado de ejecución</span>
                <div>
                  <ScheduledStatusPill status={job.status} enabled={job.isEnabled} deletionPending={job.deletionPending} />
                </div>
              </div>

              <div className="flex flex-col gap-0.5">
                <span className=" text-sm text-secondary-color">Habilitación administrativa</span>
                <span className="font-medium text-primary-color">
                  {job.isEnabled ? 'Habilitado' : 'Pausado / Deshabilitado'}
                </span>
              </div>
            </div>
          </div>
        </div>

        {/* Footer con acciones */}
        <div className="flex items-center justify-between border-t border-soft px-6 py-3 bg-muted/10">
          {onOpenHistory ? (
            <Button
              type="button"
              variant="outline"
              size="sm"
              className="gap-1.5  text-sm"
              onClick={() => {
                onOpenHistory({ id: job.id, name: job.name });
              }}
            >
              <ScrollText className="size-3.5" />
              <span>Ver bitácora</span>
            </Button>
          ) : (
            <div />
          )}

          <Button
            type="button"
            variant="ghost"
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
