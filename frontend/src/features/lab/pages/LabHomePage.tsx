import Button from "@/components/ui/AxisButton/Button";
import {
  DashboardTaskPipeline,
  DashboardTaskProgressSidebar,
} from "@/features/dashboard/components";
import type {
  DashboardTaskPipelineView,
  DashboardTaskProgressData,
  DashboardSeverityItem,
} from "@/features/dashboard/domain/types/dashboardViewModels";
import { SidePanel } from "@/shared/context/SidePanelContext";
import { KpiStatCard } from "@/shared/ui/Dashboard";
import { PageContainer } from "@/shared/ui/PageContainer/PageContainer";
import { PageHeader } from "@/shared/ui/PageHeader/PageHeader";
import SlidingNavList from "@/shared/ui/SlidingNavList";
import { LockIcon, RefreshCw, Scale, ShieldCheck } from "lucide-react";
import { useState } from "react";
import LabHomeSidePanel from "../components/LabHomeSidePanel";
import { ACCESS_CHANGE_TASK_TAB_LABELS, accessChangeTasksTabNavigation } from "@/features/access-change-tasks/domain/accessChangeTasksNavigation";

const MOCK_TASK_PROGRESS: DashboardTaskProgressData = {
  accessOperations: {
    total: 1242,
    pending: 248,
    running: 34,
    verifying: 19,
    completed: 887,
    failed: 32,
    cancelledOrRejected: 22,
    completionPercentage: 71,
  },
  modelChanges: {
    total: 386,
    pending: 74,
    running: 18,
    verifying: 21,
    completed: 251,
    failed: 9,
    cancelledOrRejected: 13,
    completionPercentage: 65,
  },
};

const TASK_PIPELINE_PRESENTATION = {
  accessOperations: {
    title: "Avance de tareas de acceso",
    navigation: accessChangeTasksTabNavigation('access'),
  },
  modelChanges: {
    title: `Avance de ${ACCESS_CHANGE_TASK_TAB_LABELS.model.toLowerCase()}`,
    navigation: accessChangeTasksTabNavigation('model'),
  },
} as const;

const MOCK_DEVIATION_SEVERITY: DashboardSeverityItem[] = [
  { severity: "Critical", label: "Crítica", count: 4, percentage: 14, colorClass: "bg-rose-500" },
  { severity: "High", label: "Alta", count: 7, percentage: 25, colorClass: "bg-amber-500" },
  { severity: "Medium", label: "Media", count: 11, percentage: 39, colorClass: "bg-yellow-500" },
  { severity: "Low", label: "Baja", count: 6, percentage: 22, colorClass: "bg-blue-500" },
];

/**
 * Subcomponente para el contenido principal del Home Dashboard
 */
function LabHomeMainContent() {
  const [taskPipelineView, setTaskPipelineView] =
    useState<DashboardTaskPipelineView>("accessOperations");
  const selectedTaskPipeline = MOCK_TASK_PROGRESS[taskPipelineView];
  const selectedTaskPresentation = TASK_PIPELINE_PRESENTATION[taskPipelineView];

  return (
    <PageContainer className="w-full flex-1 flex flex-col p-6 lg:p-6 gap-8 animate-in fade-in duration-200 mb-8">
      {/* Header Superior del Dashboard con PageHeader oficial */}
      <PageHeader
        padding="px-0 pt-0 pb-0"
        title="Tablero de Control"

        description="Tu panel de control IA - monitoreo de identidades, accesos y cumplimiento normativo"
        actions={
          <div className="flex items-center gap-2.5 shrink-0">
            <Button
              variant="ghost"
              type="button"
              className="flex items-center gap-1.5 px-3 py-1.5 text-xs font-medium"
            >
              <RefreshCw className="w-3.5 h-3.5 text-zinc-400" />
            </Button>
          </div>
        }
      />

      <div className="flex flex-col xl:flex-row gap-4">
        <DashboardTaskProgressSidebar
          data={MOCK_TASK_PROGRESS}
          severityItems={MOCK_DEVIATION_SEVERITY}
          value={taskPipelineView}
          onValueChange={setTaskPipelineView}
        />

        <section className="max-w-full h-fit w-full  flex flex-col gap-3">

          <section className="max-w-full h-fit w-full bg-white p-4 rounded-3xl flex flex-col gap-3">
            <div className=" p-2 rounded-3xl">
              <div className="grid grid-cols-2 lg:grid-cols-4 gap-6">
                <KpiStatCard
                  variant="bordered"
                  className="bg-gray-100/80 border-transparent"
                  title="Projectos Activos"
                  value="3,240"
                  trend={{ value: "+2.4%", direction: "up" }}
                  description="Más proyectos "
                  to="/persons"
                />

                <KpiStatCard
                  variant="bordered"
                  className="bg-gray-100/80 border-transparent"

                  title="Desvíos Abiertos"
                  value="142"
                  trend={{ value: "-8 resueltos", direction: "down" }}
                  description="28 requieren revisión"
                  to="/accessdeviations"
                />

                <KpiStatCard
                  variant="bordered"
                  className="bg-gray-100/80 border-transparent"
                  title="Cobertura Modelos"
                  value="87.5%"
                  trend={{ value: "+12.1%", direction: "up" }}
                  description="14 matrices activas"
                  to="/modelos"
                />

                <KpiStatCard
                  variant="bordered"
                  className="bg-gray-100/80 border-transparent"
                  title="Conectores Online"
                  value="18"
                  description="100% operativos · sincronizados hoy"
                  to="/connectors"
                />
              </div>
            </div>
            <div className="bg-gray-100/80 p-2 rounded-3xl">
              <DashboardTaskPipeline
                title={selectedTaskPresentation.title}
                data={selectedTaskPipeline}
                to={selectedTaskPresentation.navigation.to}
                state={selectedTaskPresentation.navigation.state}
              />
            </div>
          </section>
          <SlidingNavList
            title="Marcos de Cumplimiento"
            subtitle="Evaluación normativa y estándares activos"
            indicatorTone="zinc"
            defaultSelectedId="sox"
            items={[
              {
                id: "iso27001",
                label: "ISO/IEC 27001",
                subtitle: "Control de accesos y activos",
                icon: <ShieldCheck className="w-4 h-4" />,
                meta: "Pendiente",
              },
              {
                id: "sox",
                label: "SOX / Segregación SoD",

                subtitle: "Incompatibilidad de roles",
                icon: <Scale className="w-4 h-4" />,
                meta: "2 alertas",
              },
              {
                id: "pci-dss",
                label: "PCI-DSS 4.0",
                subtitle: "Cuentas y accesos privilegiados",
                icon: <LockIcon className="w-4 h-4" />,
                meta: "Crítico",
              },
            ]}
          />
        </section>
      </div>

      {/*
      <section className="grid grid-cols-1 gap-6 lg:grid-cols-2">
        <CampaignProgressCard
          progress={MOCK_CAMPAIGN_PROGRESS}
          headerRight={(
            <DashboardSectionAction to="/certification-campaigns">
              Ver campañas
            </DashboardSectionAction>
          )}
        />
      </section>

 */}




      {/* Próximas secciones se irán agregando aquí */}
    </PageContainer>
  );
}

/* const DEMO_ITEMS = [
  { id: "app-1", name: "SAP ERP Financials", secondaryText: "Finanzas & Contabilidad", category: "Core", badge: "Activo", badgeVariant: "success" as const },
  { id: "app-2", name: "Active Directory Global", secondaryText: "Directorio & Autenticación", category: "Infraestructura", badge: "Crítico", badgeVariant: "danger" as const },
  { id: "app-3", name: "Salesforce CRM Enterprise", secondaryText: "Ventas & Clientes", category: "Comercial", badge: "Cloud", badgeVariant: "primary" as const },
  { id: "app-4", name: "ServiceNow ITSM", secondaryText: "Gestión de Tickets & Accesos", category: "IT", badge: "Integrado", badgeVariant: "info" as const },
  { id: "app-5", name: "AWS Production Cloud", secondaryText: "Infraestructura Cloud US-East", category: "Cloud", badge: "Privilegiado", badgeVariant: "warning" as const },
  { id: "app-6", name: "Workday HR Suite", secondaryText: "Recursos Humanos & Nómina", category: "Core", badge: "Activo", badgeVariant: "success" as const },
  { id: "app-7", name: "Oracle Database Payroll", secondaryText: "Base de Datos Productiva", category: "Database", badge: "Crítico", badgeVariant: "danger" as const },
  { id: "app-8", name: "GitHub Enterprise SATAxis", secondaryText: "Repositorios & CI/CD", category: "DevOps", badge: "Activo", badgeVariant: "neutral" as const },
  { id: "app-9", name: "Jira Software Cloud", secondaryText: "Gestión Ágil & Proyectos", category: "Gestión", badge: "Activo", badgeVariant: "neutral" as const },
  { id: "app-10", name: "CyberArk Privileged Vault", secondaryText: "Bóveda de Cuentas PAM", category: "Seguridad", badge: "Crítico", badgeVariant: "danger" as const },
  { id: "app-11", name: "Microsoft 365 E5", secondaryText: "Colaboración & Email", category: "Colaboración", badge: "Cloud", badgeVariant: "primary" as const },
  { id: "app-12", name: "Splunk SIEM Enterprise", secondaryText: "Monitoreo & Logs de Auditoría", category: "Seguridad", badge: "Activo", badgeVariant: "success" as const },
]; */

/**
 * Página Home Lab: Orquesta el área principal y el montaje de los paneles laterales izquierdo y derecho
 */
export function LabHomePage() {
  /*   const [selectedAppIds, setSelectedAppIds] = useState<string[]>(["app-1"]);
   */
  return (
    <>
      {/* 1. Panel Lateral Izquierdo */}
      {/*  <SidePanel position="left">
        <SidePanelListSelector
          title="Catálogo"
          searchPlaceholder="Buscar aplicación..."
          items={DEMO_ITEMS}
          maxSelections={1}
          variant="minimal"
          hideActions
          maxHeight="full"
          groupByCategory={false}
          selectedIds={selectedAppIds}
          onSelectionChange={setSelectedAppIds}
        />
      </SidePanel> */}

      {/* 2. Área Principal (scrolleable de forma independiente) */}
      <LabHomeMainContent />

      {/* 3. Panel Lateral Derecho */}
      <SidePanel position="right">
        <LabHomeSidePanel accent="emerald" />
      </SidePanel>
    </>
  );
}

export default LabHomePage;
