import { AdaptiveGrid } from '@/shared/ui/AdaptiveGrid';
import { CodeBlock } from '@/shared/ui/CodeBlock/CodeBlock';
import { DateCell } from '@/shared/ui/DateCell/DateCell';
import { DetailHeader } from '@/shared/ui/DetailHeader/DetailHeader';
import {
  LabelAccordion,
  LinearPropertyRow,
} from '@/shared/ui/LabelAccordion/LabelAccordion';
import { Pill } from '@/shared/ui/Pill/Pill';
import {
  Activity,
  Calendar,
  Clock,
  Cpu,
  FileCode,
  Lock,
  Server,
  ShieldCheck,
  Zap,
} from 'lucide-react';
import React from 'react';
import type { WorkerNode, WorkerSettings } from '../../domain/workerOperation.types';
import { translateStatus } from '../../domain/workerOperationPresentation';

export interface WorkerNodeDetailProps {
  node: WorkerNode;
  settings?: WorkerSettings | null;
}

export const WorkerNodeDetail: React.FC<WorkerNodeDetailProps> = ({
  node,
  settings,
}) => {
  const normalizedStatus = node.status?.trim() || '';
  const isOnline = ['online', 'active', 'idle'].includes(normalizedStatus.toLowerCase());
  const threadPercent = node.configuredThreads > 0
    ? Math.min(100, Math.round((node.activeThreads / node.configuredThreads) * 100))
    : 0;

  return (
    <div className="flex flex-col h-full bg-background">
      {/* Header componible del drawer */}
      <DetailHeader>
        <DetailHeader.Top>
          <DetailHeader.Identity>
            <DetailHeader.Avatar
              gradient="from-blue-600 via-indigo-600 to-violet-600"
            />
            <DetailHeader.Headings>
              <DetailHeader.Title>
                <span>{node.workerName}</span>
              </DetailHeader.Title>
              <DetailHeader.Subtitle>
                <span>
                  {node.machineName || 'Host no informado'} · {node.serviceVersion ? `v${node.serviceVersion}` : 'Versión no informada'}
                </span>
              </DetailHeader.Subtitle>
            </DetailHeader.Headings>
          </DetailHeader.Identity>

          <DetailHeader.Badges>
            <Pill
              variant={isOnline ? 'emerald' : 'slate'}
              glowColor={isOnline ? '#10b981' : undefined}
              className="text-xs font-semibold"
            >
              {translateStatus(normalizedStatus)}
            </Pill>
            <Pill variant="slate" className="text-xs">
              {node.activeThreads} / {node.configuredThreads} hilos
            </Pill>
          </DetailHeader.Badges>
        </DetailHeader.Top>
      </DetailHeader>

      {/* Contenido en formato minimal drawer con 2 columnas adaptativas */}
      <div className="flex-1 min-h-0 overflow-y-auto p-4">
        <AdaptiveGrid
          cols={{ base: 1, md: 2 }}
          breakpoints={{ md: 660 }}
          gap="gap-x-10 gap-y-6"
          className="items-start"
        >
          {/* Columna Izquierda: Estado y Rendimiento */}
          <div className="space-y-6">
            <LabelAccordion
              title="Estado y Capacidad"
              defaultOpen
            >
              <LinearPropertyRow
                label="Estado"
                icon={<Activity className="w-3.5 h-3.5" />}
                tooltip="Estado de disponibilidad y actividad reportado por la instancia."
              >
                <Pill
                  variant={isOnline ? 'emerald' : 'slate'}
                  glowColor={isOnline ? '#10b981' : undefined}
                  className="text-[10px] font-semibold w-fit"
                >
                  {translateStatus(normalizedStatus)}
                </Pill>
              </LinearPropertyRow>

              <LinearPropertyRow
                label="Hilos de ejecución"
                icon={<Cpu className="w-3.5 h-3.5" />}
                tooltip="Hilos de procesamiento paralelos en ejecución respecto al máximo configurado."
              >
                <span>{node.activeThreads} activos de {node.configuredThreads} configurados</span>
              </LinearPropertyRow>

              <LinearPropertyRow
                label="Uso de capacidad"
                icon={<Zap className="w-3.5 h-3.5" />}
                tooltip="Porcentaje de hilos de procesamiento ocupados en este momento."
              >
                <div className="flex items-center gap-2 w-full max-w-[180px]">
                  <div className="flex-1 bg-muted/60 h-2 rounded-full overflow-hidden">
                    <div
                      className="bg-primary h-full rounded-full transition-all"
                      style={{ width: `${threadPercent}%` }}
                    />
                  </div>
                  <span className="text-xs font-semibold text-primary-color shrink-0">
                    {threadPercent}%
                  </span>
                </div>
              </LinearPropertyRow>

              <LinearPropertyRow
                label="Máquina / Host"
                icon={<Server className="w-3.5 h-3.5" />}
                tooltip="Nombre de la máquina o contenedor donde se ejecuta el proceso Worker."
              >
                <span className="font-mono text-xs text-primary-color">
                  {node.machineName || '—'}
                </span>
              </LinearPropertyRow>
            </LabelAccordion>

            <LabelAccordion
              title="Configuración de la Instancia"
              defaultOpen
              hasDivider
            >
              <LinearPropertyRow
                label="Versión de servicio"
                icon={<ShieldCheck className="w-3.5 h-3.5" />}
                tooltip="Versión del binario del servicio Worker en ejecución."
              >
                <span className="font-mono text-xs">{node.serviceVersion || '—'}</span>
              </LinearPropertyRow>

              <LinearPropertyRow
                label="Versión de config."
                icon={<FileCode className="w-3.5 h-3.5" />}
                tooltip="Versión del esquema de configuración aplicada a esta instancia."
              >
                <span>v{node.configVersion}</span>
              </LinearPropertyRow>

              <LinearPropertyRow
                label="Intervalo de lectura"
                icon={<Clock className="w-3.5 h-3.5" />}
                tooltip="Frecuencia en segundos con la que el Worker consulta nuevas tareas."
              >
                <span>
                  {settings?.pollIntervalSeconds != null
                    ? `${settings.pollIntervalSeconds} seg.`
                    : '—'}
                </span>
              </LinearPropertyRow>

              <LinearPropertyRow
                label="Timeout de bloqueo"
                icon={<Lock className="w-3.5 h-3.5" />}
                tooltip="Tiempo máximo de retención exclusiva antes de considerar el trabajo huérfano."
              >
                <span>
                  {settings?.lockMinutes != null
                    ? `${settings.lockMinutes} min.`
                    : '—'}
                </span>
              </LinearPropertyRow>
            </LabelAccordion>
          </div>

          {/* Columna Derecha: Tiempos y Diagnóstico */}
          <div className="space-y-6">
            <LabelAccordion
              title="Ciclo de Vida y Tiempos"
              defaultOpen
            >
              <LinearPropertyRow
                label="Inicio del servicio"
                icon={<Calendar className="w-3.5 h-3.5" />}
                tooltip="Momento en que la instancia del Worker se inició y comenzó a responder."
              >
                <DateCell value={node.startedAt} fallback="-" />
              </LinearPropertyRow>

              <LinearPropertyRow
                label="Último latido (Heartbeat)"
                icon={<Clock className="w-3.5 h-3.5" />}
                tooltip="Última señal periódica de vida enviada por el Worker."
              >
                <DateCell value={node.lastHeartbeatAt} fallback="-" />
              </LinearPropertyRow>

              <LinearPropertyRow
                label="Nivel de logging"
                icon={<Server className="w-3.5 h-3.5" />}
                tooltip="Nivel de detalle de eventos y errores registrado por el Worker."
              >
                <span>{settings?.logLevel || 'Info'}</span>
              </LinearPropertyRow>

              <LinearPropertyRow
                label="Hilos configurados"
                icon={<Cpu className="w-3.5 h-3.5" />}
                tooltip="Límite máximo de concurrencia asignado a esta instancia."
              >
                <span>{node.configuredThreads} hilos</span>
              </LinearPropertyRow>
            </LabelAccordion>

            {node.detailsJson && node.detailsJson.trim() !== '' && node.detailsJson !== '{}' && (
              <LabelAccordion
                title="Detalle Técnico Adicional"
                defaultOpen
                hasDivider
              >
                <div className="pt-1">
                  <CodeBlock
                    code={node.detailsJson}
                    language="json"
                    filename="Detalles del Worker"
                    wrapLines
                  />
                </div>
              </LabelAccordion>
            )}
          </div>
        </AdaptiveGrid>
      </div>
    </div>
  );
};
