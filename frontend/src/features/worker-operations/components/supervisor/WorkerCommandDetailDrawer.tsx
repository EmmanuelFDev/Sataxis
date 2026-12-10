import { Drawer, DrawerContent } from '@/components/ui/drawer';
import { CodeBlock } from '@/shared/ui/CodeBlock/CodeBlock';
import { DateCell } from '@/shared/ui/DateCell/DateCell';
import { Pill } from '@/shared/ui/Pill/Pill';
import { Subtitle, Title } from '@/shared/ui/Typography';
import { X } from 'lucide-react';
import type { WorkerControlCommandDto } from '../../api/workerOperations.dto';
import {
  translateCommandType,
  translateStatus,
} from '../../domain/workerOperationPresentation';

export interface WorkerCommandDetailDrawerProps {
  command: WorkerControlCommandDto | null;
  open: boolean;
  onClose: () => void;
}

export function WorkerCommandDetailContent({
  command,
}: {
  command: WorkerControlCommandDto;
}) {
  const isCompleted = command.status === 'Completed' || command.status === 'Acknowledged';
  const isFailed = command.status === 'Failed';
  const hasError = Boolean(command.errorMessage);
  const detailText = command.errorMessage || command.resultMessage || command.reason;

  let formattedDetailsJson: string | null = null;
  if (command.detailsJson && command.detailsJson.trim() !== '' && command.detailsJson.trim() !== '{}') {
    try {
      formattedDetailsJson = JSON.stringify(JSON.parse(command.detailsJson), null, 2);
    } catch {
      formattedDetailsJson = command.detailsJson;
    }
  }

  return (
    <div className="flex min-h-0 flex-1 flex-col gap-5 overflow-y-auto p-6 text-sm sataxis-custom-scrollbar">
      <div className="flex flex-col gap-2 rounded-xl bg-muted/30 p-4 border border-soft">
        <div className="flex items-center gap-1.5 text-primary-color font-semibold text-sm">
          <span>{hasError ? 'Error registrado' : 'Resultado / Motivo'}</span>
        </div>
        <div
          className={`text-sm font-normal whitespace-pre-wrap break-words leading-relaxed ${hasError ? 'text-rose-600 font-medium' : 'text-primary-color'
            }`}
        >
          {detailText?.trim() ? detailText : 'Sin mensaje adicional registrado.'}
        </div>
      </div>

      <div className="flex flex-col border-t border-soft pt-5 gap-3">
        <span className="font-semibold text-primary-color text-sm">
          Información del comando
        </span>

        <div className="grid grid-cols-1 sm:grid-cols-2 gap-3.5">
          <div className="flex flex-col gap-0.5">
            <span className="text-xs text-secondary-color">Comando</span>
            <span className="font-medium text-primary-color">
              {translateCommandType(command.commandType)}
            </span>
          </div>

          <div className="flex flex-col gap-0.5">
            <span className="text-xs text-secondary-color">Estado de ejecución</span>
            <div>
              <Pill
                variant="slate"
                glowColor={isCompleted ? 'emerald' : isFailed ? 'rose' : 'slate'}
                className="text-[10px] font-semibold"
              >
                {translateStatus(command.status)}
              </Pill>
            </div>
          </div>

          <div className="flex flex-col gap-0.5">
            <span className="text-xs text-secondary-color">Servicio / Worker</span>
            <span className="font-medium text-primary-color truncate">
              {command.targetWorkerName || 'Todos los workers'}
            </span>
          </div>

          <div className="flex flex-col items-start gap-0.5">
            <span className="text-xs text-secondary-color">Fecha de solicitud</span>
            <DateCell value={command.requestedAt} />
          </div>

          <div className="flex flex-col items-start gap-0.5">
            <span className="text-xs text-secondary-color">Recibido por Worker</span>
            <DateCell value={command.acknowledgedAt} fallback="-" />
          </div>

          <div className="flex flex-col items-start gap-0.5">
            <span className="text-xs text-secondary-color">Fecha de finalización</span>
            <DateCell value={command.completedAt} fallback="-" />
          </div>
        </div>
      </div>

      {formattedDetailsJson && (
        <div className="flex flex-col gap-2 pt-4 border-t border-soft">
          <span className="font-semibold text-primary-color text-xs uppercase tracking-wider text-secondary-color">
            Detalle técnico del comando
          </span>
          <CodeBlock
            code={formattedDetailsJson}
            language="json"
            collapsible
            defaultCollapsed={false}
          />
        </div>
      )}
    </div>
  );
}

export function WorkerCommandDetailDrawer({
  command,
  open,
  onClose,
}: WorkerCommandDetailDrawerProps) {
  if (!command) return null;

  return (
    <Drawer
      open={open}
      onOpenChange={(isOpen) => {
        if (!isOpen) onClose();
      }}
      swipeDirection="right"
    >
      <DrawerContent
        style={{ width: '52rem', maxWidth: '94vw' }}
        className="border border-soft rounded-2xl m-2 bg-white shadow-2xl p-0 flex flex-col overflow-hidden outline-none"
      >
        {/* Encabezado */}
        <div className="flex items-start justify-between px-6 py-4 border-b border-soft">
          <div className="flex flex-col gap-1 min-w-0 pr-4">
            <Title size="lg" className="truncate text-primary-color font-bold mt-1">
              {translateCommandType(command.commandType)}
            </Title>
            <Subtitle size="xs" className="text-secondary-color">
              {command.targetWorkerName
                ? `Worker de destino: ${command.targetWorkerName}`
                : 'Destinado a todos los workers activos'}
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

        <WorkerCommandDetailContent command={command} />
      </DrawerContent>
    </Drawer>
  );
}
