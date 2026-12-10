import { SHOW_ORPHAN_REFERENCES } from '@/shared/constants/orphanPresentation';
import {
  ActivityStreakCard,
  ColumnBarChart,
  DashboardListCard,
  DistributionProgressCard,
  HeatmapGridCard,
  KpiStatCard,
  ProcessProgressCard,
  PropertyListCard,
  RadialGaugeCard,
  TimelineStepFlow,
} from "@/shared/ui/Dashboard";
import { Pill } from "@/shared/ui/Pill/Pill";
import { certificationCampaignExecutionsNavigation } from "@/features/certification-process/domain/certificationCampaignsNavigation";
import {
  AlertTriangle,
  Calendar,
  CheckSquare,
  Crown,
  Filter,
  HelpCircle,
  Plug,
  Plus,
  Radio,
  Tag,
  UserCheck,
  UserX
} from "lucide-react";

export function LabDashboardTab() {
  const campaignProgress = 68;

  return (
    <div className="flex flex-col gap-8 py-2 animate-in fade-in duration-300">
      {/* 1. Indicadores Principales */}
      <section className="pb-8">
        <div className="pb-2 mb-4 border-b border-zinc-100 dark:border-zinc-800/80">
          <span className="text-xs font-semibold text-zinc-500 dark:text-zinc-400 uppercase tracking-wider">
            Indicadores Principales
          </span>
        </div>

        <div className="grid grid-cols-2 lg:grid-cols-4 gap-6">
          <KpiStatCard
            variant="open"
            title="Total Identidades"
            value="3,240"
            trend={{ value: "+2.4%", direction: "up" }}
            description="vs mes anterior"
            to="/persons"
          />

          <KpiStatCard
            variant="open"
            title="Desvíos Abiertos"
            value="142"
            trend={{ value: "-8 resueltos", direction: "down" }}
            description="28 críticos requieren acción"
            to="/accessdeviations"
          />

          <KpiStatCard
            variant="open"
            title="Cobertura Modelos"
            value="87.5%"
            trend={{ value: "+12.1%", direction: "up" }}
            description="14 matrices activas"
            to="/modelos"
          />

          <KpiStatCard
            variant="open"
            title="Conectores Online"
            value="18"
            description="100% operativos · sincronizados hoy"
            to="/connectors"
          />
        </div>
      </section>

      {/* 2. Gráficos Temporales & Distribuciones (ColumnBarChart & HeatmapGridCard) */}
      <section className="pb-8">
        <div className="grid grid-cols-1 lg:grid-cols-2 gap-8">
          {/* ColumnBarChart: Gráfico de Columnas Diario / Semanal */}
          <ColumnBarChart
            title="Desvíos Registrados por Día"
            description="Volumen diario de incidentes detectados en la última semana"
            items={[
              { label: "M", value: 38, tooltip: "Lunes: 38 desvíos" },
              { label: "T", value: 26, tooltip: "Martes: 26 desvíos" },
              { label: "W", value: 18, tooltip: "Miércoles: 18 desvíos" },
              { label: "T", value: 52, tooltip: "Jueves: 52 desvíos" },
              { label: "F", value: 41, tooltip: "Viernes: 41 desvíos" },
              { label: "S", value: 12, tooltip: "Sábado: 12 desvíos" },
              { label: "S", value: 6, tooltip: "Domingo: 6 desvíos" },
            ]}
          />

          {/* HeatmapGridCard: Matriz de Calor Hora x Día */}
          <HeatmapGridCard
            title="Ritmo de Decisiones de Campaña"
            description="Distribución horaria de revisiones y firmas"
            xLabels={["L", "M", "M", "J", "V", "S", "D"]}
            yLabels={["08h", "12h", "16h", "20h"]}
            tone="blue"
            matrix={[
              [10, 15, 10, 10, 15, 10, 10],
              [20, 20, 45, 20, 50, 10, 20],
              [35, 25, 35, 45, 75, 15, 10],
              [65, 80, 60, 85, 98, 10, 35],
            ]}
          />
        </div>
      </section>

      {/* 3. Radial Gauge (Índice de Salud / Cumplimiento) & Mesa de Decisión (Ratios) */}
      <section className="pb-8">
        <div className="grid grid-cols-1 lg:grid-cols-2 gap-8">
          {/* RadialGaugeCard: Semi-círculo con porcentaje central y métricas de soporte */}
          <RadialGaugeCard
            title="Índice de Salud de Gobierno"
            description="Evaluación consolidada de cobertura, remediación e higiene"
            score={92}
            statusText="Cumplimiento Excelente"
            tone="emerald"
            headerRight={
              <Pill showIcon glowColor="emerald">
                Nivel Óptimo
              </Pill>
            }
            metrics={[
              { label: "Cobertura Matriz", value: "87.5%" },
              { label: "Remediaciones OK", value: "94.2%" },
              { label: "Cuentas Limpias", value: "98.1%" },
            ]}
          />

          {/* DistributionProgressCard con layout='grid' */}
          <DistributionProgressCard
            title="Mesa de Decisión"
            description="Certificación Semestral Banca Minorista 2026"
            badge={
              <Pill showIcon glowColor="amber">
                Vence en 5 días
              </Pill>
            }
            total={850}
            to="/certification-campaigns"
            layout="grid"
            items={[
              { id: "app", label: "Aprobados", value: 412, colorClassName: "bg-emerald-500" },
              { id: "rev", label: "Revocados", value: 118, colorClassName: "bg-rose-500" },
              { id: "exc", label: "Excepciones", value: 48, colorClassName: "bg-amber-500" },
              { id: "pen", label: "Pendientes", value: 272, colorClassName: "bg-zinc-300 dark:bg-zinc-600" },
            ]}
            footerAlert={{
              icon: <AlertTriangle className="w-3.5 h-3.5 text-rose-600 " />,
              text: "28 registros con permisos críticos o riesgo alto",
              actionLabel: "Ver prioritarios",
              onAction: () => { },
            }}
          />
        </div>
      </section>

      {/* 4. Pipeline de Evaluación & Datos Generales + Responsables (DashboardListCard) */}
      <section className="pb-8">
        <div className="grid grid-cols-1 lg:grid-cols-3 gap-8">
          {/* Left 2 Cols: TimelineStepFlow + ActivityStreakCard */}
          <div className="lg:col-span-2 flex flex-col gap-6">
            <div>
              <div className="flex items-center justify-between pb-2 mb-3">
                <span className="text-xs font-semibold text-zinc-500 dark:text-zinc-400 uppercase tracking-wider">
                  Evaluación en Curso
                </span>
                <Pill showIcon glowColor="slate">
                  Worker Node
                </Pill>
              </div>

              <TimelineStepFlow
                steps={[
                  {
                    id: 1,
                    highlightText: "1. Extracción y normalización:",
                    title: "Población de 3,240 identidades sincronizada desde RRHH.",
                    status: "completed",
                  },
                  {
                    id: 2,
                    highlightText: "2. Cruce matricial de roles:",
                    title: `Evaluando cuentas activas vs matriz de permisos (${campaignProgress}%).`,
                    status: "active",
                    description: "Proceso batch ejecutado en segundo plano. Sin bloqueos detectados.",
                  },
                  {
                    id: 3,
                    highlightText: "3. Generación de desvíos:",
                    title: "Remediación y notificación automática a responsables.",
                    status: "pending",
                  },
                ]}
              />
            </div>

            <ActivityStreakCard
              title="Actividad de Procesamiento"
              subtitle="Últimos 20 bloques computados"
              activityLevels={[2, 3, 3, 2, 1, 3, 3, 2, 2, 1, 3, 3, 2, 0, 1, 2, 3, 3, 2, 3]}
              rightSlot={<span className="text-xs text-zinc-500 font-medium">342 ops/min</span>}
            />
          </div>

          {/* Right 1 Col: PropertyListCard + DashboardListCard (Responsables) */}
          <div className="flex flex-col gap-6">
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

            <DashboardListCard
              title="Responsables asignados"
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
                  avatar: { initials: "DA", tone: "orange", dot: "online" },
                  title: "Daniel Anderson",
                  subtitle: "Director de Auditoría",
                  tag: "Auditoría",
                  tagTone: "purple",
                  onClick: () => { },
                },
                {
                  id: "m-2",
                  avatar: { initials: "AM", tone: "blue", dot: "online" },
                  title: "Andrew Miller",
                  subtitle: "Product Owner IAM",
                  tag: "Gobierno",
                  tagTone: "amber",
                  onClick: () => { },
                },
                {
                  id: "m-3",
                  avatar: { initials: "ED", tone: "emerald", dot: "idle" },
                  title: "Emily Davis",
                  subtitle: "Oficial de Seguridad",
                  tag: "Seguridad",
                  tagTone: "emerald",
                  onClick: () => { },
                },
              ]}
            />
          </div>
        </div>
      </section>

      {/* 5. Integraciones y Conectores (DashboardListCard) & Procesos en Ejecución */}
      <section className="pb-8">
        <div className="grid grid-cols-1 lg:grid-cols-2 gap-8">
          <DashboardListCard
            title="Integraciones & Conectores"
            subtitle="Estado de sincronización y capacidades"
            actions={
              <button
                type="button"
                className="flex items-center gap-1 px-2 py-0.5 text-[11px] font-medium text-zinc-600 dark:text-zinc-300 border border-zinc-200 dark:border-zinc-800 rounded-md hover:bg-zinc-50 dark:hover:bg-zinc-900 transition-colors cursor-pointer"
              >
                <Filter className="w-3 h-3 text-zinc-400" />
                <span>Filtrar</span>
              </button>
            }
            items={[
              {
                id: "c-1",
                icon: <Plug className="w-3.5 h-3.5 text-zinc-600 dark:text-zinc-300" />,
                title: "Active Directory Central",
                subtitle: "LDAP / AD · Sync: Hace 4 min",
                tag: "Remediación",
                tagTone: "purple",
                rightSlot: <Pill showIcon glowColor="emerald">OK</Pill>,
                to: "/connectors/1",
              },
              {
                id: "c-2",
                icon: <Plug className="w-3.5 h-3.5 text-zinc-600 dark:text-zinc-300" />,
                title: "SAP ERP Producción",
                subtitle: "SAP RFC · Sync: Hace 12 min",
                tag: "Remediación",
                tagTone: "purple",
                rightSlot: <Pill showIcon glowColor="emerald">OK</Pill>,
                to: "/connectors/2",
              },
              {
                id: "c-3",
                icon: <Plug className="w-3.5 h-3.5 text-zinc-600 dark:text-zinc-300" />,
                title: "Core Bancario AS400",
                subtitle: "IBM iSeries · Sync: Hace 25 min",
                tag: "Lectura",
                tagTone: "neutral",
                rightSlot: <Pill showIcon glowColor="amber">Aviso</Pill>,
                to: "/connectors/3",
              },
              {
                id: "c-4",
                icon: <Plug className="w-3.5 h-3.5 text-zinc-600 dark:text-zinc-300" />,
                title: "AWS Identity Center",
                subtitle: "REST SCIM · Sync: Hace 2 min",
                tag: "Remediación",
                tagTone: "purple",
                rightSlot: <Pill showIcon glowColor="emerald">OK</Pill>,
                to: "/connectors/4",
              },
            ]}
          />

          <ProcessProgressCard
            title="Procesos en Ejecución"
            description="Monitoreo de tareas por lotes y ejecuciones activas"
            actionLabel="Ver todos"
            to="/certification-campaigns"
            items={[
              {
                id: "p-1",
                title: "Certificación Semestral Banca Minorista",
                subtitle: "En evaluación",
                progress: campaignProgress,
                total: 850,
                completed: Math.round((850 * campaignProgress) / 100),
                ...certificationCampaignExecutionsNavigation('p-1'),
              },
              {
                id: "p-2",
                title: "Revisión Extraordinaria Cuentas Privilegiadas",
                subtitle: "Pendiente firma",
                progress: 100,
                total: 120,
                completed: 120,
                ...certificationCampaignExecutionsNavigation('p-2'),
              },
            ]}
          />
        </div>
      </section>

      {/* 6. Desglose de Severidad & Atención y Riesgos (DashboardListCard) */}
      <section className="pb-8 last:pb-0">
        <div className="grid grid-cols-1 lg:grid-cols-2 gap-8">
          <DistributionProgressCard
            title="Desglose por Severidad"
            description="Distribución proporcional de riesgos detectados"
            total={142}
            to="/accessdeviations"
            layout="list"
            items={[
              { label: "Crítica", value: 28, colorClassName: "bg-rose-500", to: "/accessdeviations?severity=Critical" },
              { label: "Alta", value: 45, colorClassName: "bg-amber-500", to: "/accessdeviations?severity=High" },
              { label: "Media", value: 52, colorClassName: "bg-blue-500", to: "/accessdeviations?severity=Medium" },
              { label: "Baja", value: 17, colorClassName: "bg-zinc-400 dark:bg-zinc-600", to: "/accessdeviations?severity=Low" },
            ]}
          />

          <DashboardListCard
            title="Atención & Riesgos"
            subtitle="Anomalías detectadas en catálogos e identidades"
            actions={
              <Pill showIcon glowColor="rose">
                48 alertas
              </Pill>
            }
            items={[
              ...(SHOW_ORPHAN_REFERENCES ? [{
                id: "a-1",
                icon: <UserX className="w-3.5 h-3.5 text-rose-600 " />,
                title: "Cuentas Huérfanas",
                subtitle: "14 cuentas sin identidad asignada en RRHH",
                tag: "Crítico",
                tagTone: "rose",
                to: "/accounts?filter=orphan",
              }] : []),
              {
                id: "a-2",
                icon: <Crown className="w-3.5 h-3.5 text-amber-600 dark:text-amber-400" />,
                title: "Cuentas Privilegiadas",
                subtitle: "28 accesos de administrador/root en plataformas",
                tag: "Atención",
                tagTone: "amber",
                to: "/accounts?filter=privileged",
              },
              {
                id: "a-3",
                icon: <HelpCircle className="w-3.5 h-3.5 text-amber-600 dark:text-amber-400" />,
                title: "Identidades sin Supervisor",
                subtitle: "6 empleados activos sin responsable asignado",
                tag: "Atención",
                tagTone: "amber",
                to: "/persons?filter=no-manager",
              },
            ]}
          />
        </div>
      </section>
    </div>
  );
}

export default LabDashboardTab;
