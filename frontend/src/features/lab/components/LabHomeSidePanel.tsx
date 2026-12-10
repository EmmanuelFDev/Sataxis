import { SidePanel } from "@/shared/context/SidePanelContext";
import {
  ActivityStreakCard,
  DashboardListCard,
  HeatmapGridCard,
  PropertyListCard,
  type HeatmapTone,
} from "@/shared/ui/Dashboard";
import { Pill } from "@/shared/ui/Pill/Pill";
import { SegmentedControl } from "@/shared/ui/SegmentedControl";
import {
  Calendar,
  CheckSquare,
  Plus,
  Radio,
  Tag,
  UserCheck,
} from "lucide-react";
import { useState } from "react";

type SidePanelTab = "info" | "activity" | "members";

export interface LabHomeSidePanelProps {
  accent?: HeatmapTone;
}

export function LabHomeSidePanel({ accent = "green" }: LabHomeSidePanelProps) {
  const [activeTab, setActiveTab] = useState<SidePanelTab>("info");

  return (
    <>
      {/*    <SidePanel.Header title="Ficha de Certificación" /> */}
      <SidePanel.Container gap="lg">
        {/* 1. Selector Segmentado Superior */}
        <div className="sticky top-0 bg-main-container z-10 pb-1 -mt-1 pt-1 backdrop-blur-xs">
          <SegmentedControl<SidePanelTab>
            value={activeTab}
            onChange={setActiveTab}
            items={[
              { id: "info", label: "Info" },
              { id: "activity", label: "Actividad" },
              { id: "members", label: "Equipo" },
            ]}
          />
        </div>

        {/* 2. Main Info / Datos Generales */}
        {(activeTab === "info" || activeTab === "members") && (
          <PropertyListCard
            title="Datos Generales"
            variant="open"
            items={[
              {
                label: "Creador",
                icon: <UserCheck className="w-3.5 h-3.5" />,
                value: <span>Mauro Dimare</span>,
              },
              {
                label: "Fecha de inicio",
                icon: <Calendar className="w-3.5 h-3.5" />,
                value: "26 Ago 2026",
              },
              {
                label: "Estado",
                icon: <Radio className="w-3.5 h-3.5" />,
                value: (
                  <Pill variant="slate" type="bordered" showIcon glowColor="emerald">
                    Activa
                  </Pill>
                ),
              },
              {
                label: "Etiquetas",
                icon: <Tag className="w-3.5 h-3.5" />,
                value: "Banca, Retail",
                onClick: () => { },
              },
              {
                label: "Desvíos generados",
                icon: <CheckSquare className="w-3.5 h-3.5" />,
                value: "28 críticos",
                onClick: () => { },
              },
            ]}
          />
        )}

        {/* 3. Actividad Continua */}
        {(activeTab === "info" || activeTab === "activity") && (
          <ActivityStreakCard
            title="Actividad de Campaña"
            subtitle="Últimos 20 bloques computados"
            activityLevels={[2, 3, 3, 2, 1, 3, 3, 2, 2, 1, 3, 3, 2, 0, 1, 2, 3, 3, 2, 3]}
            tone={accent === "green" || accent === "emerald" ? "emerald" : accent === "rose" || accent === "pink" ? "rose" : accent === "red" ? "red" : "blue"}
            rightSlot="342 ops/min"
          />
        )}

        {/* 4. Responsables Asignados */}
        {(activeTab === "info" || activeTab === "members") && (
          <DashboardListCard
            title="Responsables"
            count={3}
            actions={
              <button
                type="button"
                className="p-1 text-zinc-400 hover:text-zinc-900 dark:hover:text-zinc-100 rounded transition-colors cursor-pointer"
                title="Asignar responsable"
              >
                <Plus className="w-3.5 h-3.5" />
              </button>
            }
            items={[
              {
                id: "m-1",
                avatar: { dot: "online" },
                title: "Daniel Anderson",
                subtitle: "Director de Auditoría",
                tag: "Auditoría",
                tagTone: "slate",
                onClick: () => { },
              },
              {
                id: "m-3",
                avatar: { dot: "offline" },
                title: "Emily Davis",
                subtitle: "Oficial de Seguridad",
                tag: "Gobierno",
                tagTone: "slate",
                onClick: () => { },
              },
              {
                id: "m-2",
                avatar: { dot: "idle" },
                title: "Andrew Miller",
                subtitle: "Product Owner IAM",
                tag: "Seguridad",
                tagTone: "emerald",
                onClick: () => { },
              },
            ]}
          />
        )}



        {/* 5. Mapa de Calor (Heatmap) - Abajo de todo */}
        {(activeTab === "info" || activeTab === "activity") && (
          <HeatmapGridCard
            title="Densidad de Decisiones"
            description="Volumen de revisiones y firmas por franja y día"
            xLabels={["L", "M", "M", "J", "V", "S", "D"]}
            yLabels={["08h", "12h", "16h", "20h"]}
            tone={accent}
            matrix={[
              [15, 25, 40, 30, 20, 10, 5],
              [45, 80, 95, 70, 85, 15, 10],
              [60, 90, 85, 95, 75, 20, 10],
              [20, 35, 45, 30, 15, 60, 40],
            ]}
          />
        )}

      </SidePanel.Container>
    </>
  );
}

export default LabHomeSidePanel;
