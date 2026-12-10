import { Drawer, DrawerContent } from "@/components/ui/drawer";
import { Pill } from "@/shared/ui/Pill/Pill";
import { Subtitle, Title } from "@/shared/ui/Typography";
import { AlertCircle, Calendar, ChevronRight, ExternalLink, X } from "lucide-react";
import { Link } from "react-router-dom";
import type { ConnectorIncidentItem } from "../domain/types/dashboardViewModels";
import { useDisplayTimeZone } from "@/services/displayTimeZone";
import { formatUtcInSystemTimeZone } from "@/services/systemTimeZone";

interface DashboardIncidentsDrawerProps {
  open: boolean;
  onOpenChange: (open: boolean) => void;
  incidents: ConnectorIncidentItem[];
}

interface ConnectorIncidentCardProps {
  incident: ConnectorIncidentItem;
  onNavigate: () => void;
  timeZone: string;
}

function ConnectorIncidentCard({ incident, onNavigate, timeZone }: ConnectorIncidentCardProps) {
  return (
    <div className="p-4 rounded-xl border border-soft bg-zinc-50/40 /40 flex flex-col gap-3 text-xs select-none">
      {/* Fila 1: Nombre del conector, errores y fecha/hora */}
      <div className="flex items-center justify-between gap-3">
        <div className="flex items-center gap-2 min-w-0">
          <span className="font-semibold text-primary-color text-sm truncate">
            {incident.connectorName}
          </span>
          <Pill variant="rose" size="xs" type="muted">
            {incident.errorCount} {incident.errorCount === 1 ? "error" : "errores"}
          </Pill>
          {incident.warningCount > 0 && (
            <Pill variant="amber" size="xs" type="muted">
              {incident.warningCount} {incident.warningCount === 1 ? "advertencia" : "advertencias"}
            </Pill>
          )}
        </div>
        <div className="flex items-center gap-2 shrink-0 text-secondary-color text-[11px]">
          <div className="flex items-center gap-1">
            <Calendar className="w-3.5 h-3.5 text-zinc-400" />
            <span>{formatUtcInSystemTimeZone(incident.startedAt, timeZone)}</span>
          </div>
          <span>·</span>
          <span>{incident.timeAgo}</span>
        </div>
      </div>

      {/* Fila 2: Causa o Summary */}
      <div className="flex flex-col gap-1.5">
        <span className="text-[11px] font-medium text-secondary-color">
          {"Detalle:"}
        </span>
        {incident.hasUsefulSummary ? (
          <div className="p-2.5 rounded-lg bg-rose-50/60 dark:bg-rose-950/30 border border-rose-200/70 dark:border-rose-900/50 text-xs font-mono text-rose-900 dark:text-rose-200 break-words leading-relaxed">
            {incident.summary}
          </div>
        ) : (
          <div className="p-2.5 rounded-lg bg-zinc-100/70 /60 border border-soft text-xs text-secondary-color leading-relaxed">
            La ejecución finalizó con errores. Consulta los logs para conocer la causa.
          </div>
        )}
      </div>

      {/* Fila 3: Acción hacia la ejecución del conector */}
      <div className="flex items-center justify-end pt-2.5 border-t border-soft">
        <Link
          to={incident.actionUrl}
          state={incident.actionState}
          onClick={onNavigate}
          className="inline-flex items-center gap-1 text-xs font-medium text-primary-color hover:underline transition-colors"
        >
          <span>Abrir conectores</span>
          <ChevronRight className="w-3.5 h-3.5" />
        </Link>
      </div>
    </div>
  );
}

/**
 * DashboardIncidentsDrawer: Slide-over con el detalle de ejecuciones fallidas de conectores.
 * Muestra el conector, runNumber, fecha/hora, conteo de errores/advertencias, estado y summary.
 * La advertencia superior contiene el enlace a la bitácora completa de logs.
 */
export function DashboardIncidentsDrawer({
  open,
  onOpenChange,
  incidents,
}: DashboardIncidentsDrawerProps) {
  const timeZone = useDisplayTimeZone();
  return (
    <Drawer open={open} onOpenChange={onOpenChange} swipeDirection="right">
      <DrawerContent
        style={{ width: "42rem", maxWidth: "94vw" }}
        className="border border-soft rounded-2xl m-2 bg-white  shadow-2xl p-0 flex flex-col overflow-hidden outline-none"
      >
        {/* Header del Drawer */}
        <div className="flex items-start justify-between px-5 py-4 border-b border-soft">
          <div className="flex flex-col min-w-0">
            <div className="flex items-center gap-2">
              <Title size="lg">Ejecuciones fallidas</Title>
              <p className="text-secondary-color">Fechas de eventos en {timeZone}.</p>
              {incidents.length > 0 && (
                <Pill variant="rose" size="xs" type="bordered">
                  {incidents.length}
                </Pill>
              )}
            </div>
            <Subtitle size="xs" className="mt-0.5">
              Detalle de los incidentes recientes y su causa reportada
            </Subtitle>
          </div>
          <button
            type="button"
            onClick={() => onOpenChange(false)}
            className="p-1.5 rounded-lg text-secondary-color hover:text-primary-color hover:bg-zinc-100 dark:hover:bg-zinc-800 transition-colors cursor-pointer"
            aria-label="Cerrar"
          >
            <X className="w-4 h-4" />
          </button>
        </div>

        {/* Nota contextual sobre el alcance de las ejecuciones del Workbench con enlace a logs */}
        <div className="px-5 py-2.5 bg-amber-50/50 dark:bg-amber-950/20 border-b border-amber-200/50 dark:border-amber-900/30 flex items-center justify-between gap-3 text-xs text-amber-900 dark:text-amber-200">
          <div className="flex items-center gap-2 min-w-0 flex-1">
            <AlertCircle className="w-3.5 h-3.5 shrink-0 text-amber-600 dark:text-amber-400" />
            <span>
              Estos incidentes corresponden a las ejecuciones recientes que devuelve el Workbench, no a un historial completo.
            </span>
          </div>
          <Link
            to="/worker-logs"
            onClick={() => onOpenChange(false)}
            className="inline-flex items-center gap-1 font-semibold underline underline-offset-2 shrink-0 text-amber-950 dark:text-amber-100 hover:text-amber-800 dark:hover:text-amber-300 transition-colors"
          >
            <span>Ver logs</span>
            <ExternalLink className="w-3 h-3" />
          </Link>
        </div>

        {/* Lista de incidentes */}
        <div className="flex-1 min-h-0 p-5 overflow-y-auto sataxis-custom-scrollbar flex flex-col gap-3.5">
          {incidents.length === 0 ? (
            <div className="py-16 text-center text-xs text-zinc-400 dark:text-zinc-500">
              No se registran ejecuciones recientes con error en los conectores.
            </div>
          ) : (
            incidents.map((incident) => (
              <ConnectorIncidentCard
                key={incident.id}
                incident={incident}
                timeZone={timeZone}
                onNavigate={() => onOpenChange(false)}
              />
            ))
          )}
        </div>
      </DrawerContent>
    </Drawer>
  );
}

export default DashboardIncidentsDrawer;
