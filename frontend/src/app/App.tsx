import type { ReactNode } from "react";
import { lazy, Suspense, useEffect } from "react";
import { Navigate, Route, Routes } from "react-router-dom";
import { PrivateRoute } from "../features/auth/PrivateRoute";
import { SataxisDialogHost } from "../features/dialogs/SataxisDialogs";
import { MainLayout } from "../layouts/MainLayout";
import { EmailResourcePage } from '../features/notifications/EmailResourcePage';
import { NotificationsPage } from '../features/notifications/NotificationsPage';
import { getApiBaseUrl, getToken } from "../services/api";
import { SystemTimeZoneGate } from "../features/system-time-zone/SystemTimeZoneGate";
import { ExecutionQueueRealtimeProvider } from "../shared/governed-operations/ExecutionQueueRealtimeProvider";
import { GovernedOperationToastProvider } from "../shared/governed-operations/GovernedOperationToastProvider";
import { EntityOperationContextProvider } from "../shared/governed-operations/EntityOperationContextProvider";
import { BreadcrumbActionsPending } from "../shared/ui/Breadcrumbs/Breadcrumbs";
import "./DataGrid.css";

const LoginPage = lazy(() =>
  import("../features/login/pages/LoginPage").then((module) => ({
    default: module.LoginPage,
  })),
);
const DashboardPage = lazy(() =>
  import("../features/dashboard/pages/DashboardPage").then((module) => ({
    default: module.DashboardPage,
  })),
);
const OrgTreePage = lazy(() =>
  import("../features/org-tree/pages/OrgTreePage").then((module) => ({
    default: module.OrgTreePage,
  })),
);
const OrgUnitsPage = lazy(() =>
  import("../features/organization-units/pages/OrgUnitsPage").then((module) => ({
    default: module.OrgUnitsPage,
  })),
);
const OrganizationUnitTypesPage = lazy(() =>
  import("../features/organization-unit-types/pages/OrganizationUnitTypesPage").then((module) => ({
    default: module.OrganizationUnitTypesPage,
  })),
);
const BusinessProcessesPage = lazy(() =>
  import("../features/business-processes/pages/BusinessProcessesPage").then((module) => ({
    default: module.BusinessProcessesPage,
  })),
);
const CostCentersPage = lazy(() =>
  import("../features/cost-centers/pages/CostCentersPage").then((module) => ({
    default: module.CostCentersPage,
  })),
);
const TechnicalPlatformsPage = lazy(() =>
  import("../features/technical-platforms/pages/TechnicalPlatformsPage").then((module) => ({
    default: module.TechnicalPlatformsPage,
  })),
);
const AccountsPage = lazy(() =>
  import("../features/accounts/pages/AccountsPage").then((module) => ({ default: module.AccountsPage })),
);
const AuditPage = lazy(() =>
  import("../features/audit/pages/AuditPage").then((module) => ({
    default: module.AuditPage,
  })),
);
const EnterpriseOperationsPage = lazy(() =>
  import("../features/enterprise-operations/pages/EnterpriseOperationsPage").then((module) => ({
    default: module.EnterpriseOperationsPage,
  })),
);
const CertificationProcessPage = lazy(() =>
  import("../features/certification-process/pages/CertificationProcessPage").then((module) => ({
    default: module.CertificationProcessPage,
  })),
);
const CertificationProcessPreviewPage = lazy(() =>
  import("../features/certification-process/pages/CertificationProcessPreviewPage").then((module) => ({
    default: module.CertificationProcessPreviewPage,
  })),
);
const CertificationExecutionsPage = lazy(() =>
  import("../features/certification-process/pages/CertificationExecutionsPage").then((module) => ({
    default: module.CertificationExecutionsPage,
  })),
);

const ConnectorsPage = lazy(() =>
  import("../features/connectors/pages/ConnectorsPage").then((module) => ({
    default: module.ConnectorsPage,
  })),
);
const TechnicalConnectionsPage = lazy(() =>
  import("../features/connectors/pages/TechnicalConnectionsPage").then((module) => ({
    default: module.TechnicalConnectionsPage,
  })),
);
const AccessDeviationsPage = lazy(() =>
  import("../features/access-deviations/pages/AccessDeviationsPage").then((module) => ({
    default: module.AccessDeviationsPage,
  })),
);
const PersonsPage = lazy(() =>
  import("../features/persons/pages/PersonsPage").then((module) => ({
    default: module.PersonsPage,
  })),
);
const ResponsiblePage = lazy(() =>
  import("../features/responsibles/pages/ResponsiblePage").then((module) => ({
    default: module.ResponsiblePage,
  })),
);
const ResponsibleDetailPage = lazy(() =>
  import("../features/responsibles/pages/ResponsibleDetailPage").then((module) => ({
    default: module.ResponsibleDetailPage,
  })),
);
const BusinessApplicationsPage = lazy(() =>
  import("../features/business-applications/pages/BusinessApplicationsPage").then((module) => ({
    default: module.BusinessApplicationsPage,
  })),
);
const PositionLaborRoleModelPage = lazy(() =>
  import("../features/positions/pages/PositionsPage").then((module) => ({
    default: module.PositionsPage,
  })),
);
const LaborRolesPage = lazy(() =>
  import("../features/labor-roles/pages/LaborRolesPage").then((module) => ({
    default: module.LaborRolesPage,
  })),
);
const CompanyInfoPage = lazy(() =>
  import("../features/companies/pages/CompanyInfoPage").then((module) => ({
    default: module.CompanyInfoPage,
  })),
);
const SystemSettingsPage = lazy(() =>
  import("../features/system-settings/pages/SystemSettingsPage").then((module) => ({
    default: module.SystemSettingsPage,
  })),
);
const ReportsCatalogPage = lazy(() =>
  import("../features/reports-catalog/pages/ReportsCatalogPage").then((module) => ({
    default: module.ReportsCatalogPage,
  })),
);
const ReportsHubPage = lazy(() =>
  import("../features/reports-catalog/pages/ReportsHubPage").then((module) => ({
    default: module.ReportsHubPage,
  })),
);
const ReportsHistoryPage = lazy(() =>
  import("../features/reports-history/pages/ReportsHistoryPage").then((module) => ({
    default: module.ReportsHistoryPage,
  })),
);
const ScheduledProcessesPage = lazy(() =>
  import("../features/worker-operations/pages/ScheduledProcessesPage").then((module) => ({
    default: module.ScheduledProcessesPage,
  })),
);
const AgileOverviewPage = lazy(() =>
  import("../features/agile-governance/overview/pages/AgileOverviewPage").then((module) => ({ default: module.AgileOverviewPage })),
);
const TribesPage = lazy(() =>
  import("../features/agile-governance/structures/tribes/pages/TribesPage").then((module) => ({ default: module.TribesPage })),
);
const SquadsPage = lazy(() =>
  import("../features/agile-governance/structures/squads/pages/SquadsPage").then((module) => ({ default: module.SquadsPage })),
);
const ChaptersPage = lazy(() =>
  import("../features/agile-governance/structures/chapters/pages/ChaptersPage").then((module) => ({ default: module.ChaptersPage })),
);
const GuildsPage = lazy(() =>
  import("../features/agile-governance/structures/guilds/pages/GuildsPage").then((module) => ({ default: module.GuildsPage })),
);
const AgileRolesPage = lazy(() =>
  import("../features/agile-governance/roles/pages/AgileRolesPage").then((module) => ({ default: module.AgileRolesPage })),
);
const AgileRoleConfigurationsPage = lazy(() =>
  import("../features/agile-governance/role-configurations/pages/AgileRoleConfigurationsPage").then((module) => ({ default: module.AgileRoleConfigurationsPage })),
);
const WorkerOperationsPage = lazy(() =>
  import("../features/worker-operations/pages/WorkerOperationsPage").then((module) => ({
    default: module.WorkerOperationsPage,
  })),
);
const WorkerLogsPage = lazy(() =>
  import("../features/worker-logs/pages/WorkerLogsPage").then((module) => ({
    default: module.WorkerLogsPage,
  })),
);
const SysRolesPage = lazy(() =>
  import("../features/sysroles/pages/SysRolesPage").then((module) => ({
    default: module.SysRolesPage,
  })),
);
const SysUsersPage = lazy(() =>
  import("../features/sysusers/pages/SysUsersPage").then((module) => ({
    default: module.SysUsersPage,
  })),
);
const SysGroupsPage = lazy(() =>
  import("../features/sysgroups/pages/SysGroupsPage").then((module) => ({
    default: module.SysGroupsPage,
  })),
);
const FunctionalAccessCatalogPage = lazy(() =>
  import("../features/functional-access/pages/FunctionalAccessCatalogPage").then((module) => ({
    default: module.FunctionalAccessCatalogPage,
  })),
);
const AccessChangeTasksPage = lazy(() =>
  import("../features/access-change-tasks/pages/AccessChangeTasksPage").then((module) => ({
    default: module.AccessChangeTasksPage,
  })),
);
const AccessApprovalPolicyPage = lazy(() =>
  import("../features/access-approval-policy/pages/AccessApprovalPolicyPage").then((module) => ({
    default: module.AccessApprovalPolicyPage,
  })),
);
const AccessGovernancePoliciesPage = lazy(() =>
  import("../features/access-governance-policies/pages/AccessGovernancePoliciesPage").then((module) => ({
    default: module.AccessGovernancePoliciesPage,
  })),
);
const SplitLayoutLabPage = lazy(() =>
  import("../features/lab/pages/SplitLayoutLabPage").then((module) => ({
    default: module.SplitLayoutLabPage,
  })),
);
const DrawerLayoutLabPage = lazy(() =>
  import("../features/lab/pages/DrawerLayoutLabPage").then((module) => ({
    default: module.DrawerLayoutLabPage,
  })),
);
const LabHomePage = lazy(() =>
  import("../features/lab/pages/LabHomePage").then((module) => ({
    default: module.LabHomePage,
  })),
);
const ScopeDimensionsLabPage = lazy(() =>
  import("../features/lab/pages/ScopeDimensionsLabPage").then((module) => ({
    default: module.ScopeDimensionsLabPage,
  })),
);
const CertificationPreviewLabPage = lazy(() =>
  import("../features/lab/pages/CertificationPreviewLabPage").then((module) => ({
    default: module.CertificationPreviewLabPage,
  })),
);

function useApiKeepAlive() {
  useEffect(() => {
    let disposed = false;

    const ping = async () => {
      if (disposed || !getToken()) return;
      try {
        const baseUrl = await getApiBaseUrl();
        const token = getToken();
        await fetch(`${baseUrl}/api/health/ping`, {
          method: "GET",
          cache: "no-store",
          keepalive: true,
          headers: token ? { Authorization: `Bearer ${token}` } : undefined,
        });
      } catch {
        // El keepalive no interrumpe la operación del usuario; solo evita que IIS/API queden fríos.
      }
    };

    void ping();
    const timer = window.setInterval(() => {
      void ping();
    }, 60_000);

    return () => {
      disposed = true;
      window.clearInterval(timer);
    };
  }, []);
}

function LazyPage({ children }: { children: ReactNode }) {
  return (
    <Suspense fallback={<><BreadcrumbActionsPending /><LoadingFallBack /></>}>
      {children}
    </Suspense>
  );
}

import { LoadingFallBack } from "@/components/ui/Loaders/LoadingFallBack";
import { Toaster } from "sonner";
import { TooltipProvider } from "../components/ui/tooltip";
import { ApprovalHost } from "@/shared/ui/ApprovalCard";

export function App() {
  useApiKeepAlive();

  return (
    <TooltipProvider>
      <Toaster position="bottom-right" richColors={false} />
      <SataxisDialogHost />
      <ApprovalHost defaultPosition="bottom-right" />
      <Routes>
        <Route
          path="/login"
          element={
            <LazyPage>
              <LoginPage />
            </LazyPage>
          }
        />
        <Route
          path="/"
          element={
            <PrivateRoute>
              <ExecutionQueueRealtimeProvider>
                <GovernedOperationToastProvider>
                  <SystemTimeZoneGate>
                    <EntityOperationContextProvider>
                      <MainLayout />
                    </EntityOperationContextProvider>
                  </SystemTimeZoneGate>
                </GovernedOperationToastProvider>
              </ExecutionQueueRealtimeProvider>
            </PrivateRoute>
          }
        >
          <Route
            index
            element={
              <LazyPage>
                <DashboardPage />
              </LazyPage>
            }
          />
          <Route
            path="companies"
            element={
              <LazyPage>
                <CompanyInfoPage />
              </LazyPage>
            }
          />
          <Route
            path="org-tree"
            element={
              <LazyPage>
                <OrgTreePage />
              </LazyPage>
            }
          />
          <Route path="matrices" element={<Navigate to="/" replace />} />
          <Route
            path="audit"
            element={
              <LazyPage>
                <AuditPage />
              </LazyPage>
            }
          />
          <Route
            path="worker-operations"
            element={
              <LazyPage>
                <WorkerOperationsPage />
              </LazyPage>
            }
          />
          <Route
            path="worker-logs"
            element={
              <LazyPage>
                <WorkerLogsPage />
              </LazyPage>
            }
          />
          <Route
            path="enterprise-operations"
            element={
              <LazyPage>
                <EnterpriseOperationsPage />
              </LazyPage>
            }
          />
          <Route
            path="certification-process"
            element={
              <LazyPage>
                <CertificationProcessPage />
              </LazyPage>
            }
          />
          <Route
            path="certification-process/preview"
            element={
              <LazyPage>
                <CertificationProcessPreviewPage />
              </LazyPage>
            }
          />
          <Route
            path="certification-campaigns"
            element={
              <LazyPage>
                <CertificationExecutionsPage />
              </LazyPage>
            }
          />
          <Route
            path="technicalconnections"
            element={
              <LazyPage>
                <TechnicalConnectionsPage />
              </LazyPage>
            }
          />
          <Route
            path="connectors"
            element={
              <LazyPage>
                <ConnectorsPage />
              </LazyPage>
            }
          />
          <Route path="sodrules" element={<Navigate to="/" replace />} />
          <Route
            path="persons"
            element={
              <LazyPage>
                <PersonsPage />
              </LazyPage>
            }
          />
          <Route
            path="persons/:id"
            element={
              <LazyPage>
                <PersonsPage />
              </LazyPage>
            }
          />

          <Route
            path="accessdeviations"
            element={
              <LazyPage>
                <AccessDeviationsPage />
              </LazyPage>
            }
          />
          <Route path="matrix-import" element={<Navigate to="/" replace />} />
          <Route
            path="responsibles"
            element={
              <LazyPage>
                <ResponsiblePage />
              </LazyPage>
            }
          />
          <Route
            path="responsibles/detail"
            element={
              <LazyPage>
                <ResponsibleDetailPage />
              </LazyPage>
            }
          />
          <Route path="access-model" element={<Navigate to="/" replace />} />
          <Route
            path="positions"
            element={
              <LazyPage>
                <PositionLaborRoleModelPage />
              </LazyPage>
            }
          />
          <Route path="positionlaborroles" element={<Navigate to="/positions" replace />} />
          <Route path="accounts" element={<LazyPage><AccountsPage /></LazyPage>} />
          <Route path="accounts/:id" element={<LazyPage><AccountsPage /></LazyPage>} />
          <Route
            path="laborroles"
            element={
              <LazyPage>
                <LaborRolesPage />
              </LazyPage>
            }
          />
          <Route
            path="technicalroles"
            element={
              <LazyPage>
                <FunctionalAccessCatalogPage initialView="technicalroles" />
              </LazyPage>
            }
          />
          <Route
            path="technicalrolepermissions"
            element={
              <LazyPage>
                <FunctionalAccessCatalogPage initialView="technicalrolepermissions" />
              </LazyPage>
            }
          />
          <Route
            path="technicalpermissions"
            element={
              <LazyPage>
                <FunctionalAccessCatalogPage initialView="technicalpermissions" />
              </LazyPage>
            }
          />
          <Route
            path="applications"
            element={
              <LazyPage>
                <BusinessApplicationsPage />
              </LazyPage>
            }
          />
          <Route
            path="technicalplatforms"
            element={
              <LazyPage>
                <TechnicalPlatformsPage />
              </LazyPage>
            }
          />
          <Route
            path="system-parameters"
            element={
              <LazyPage>
                <SystemSettingsPage />
              </LazyPage>
            }
          />
          <Route
            path="sysusers"
            element={
              <LazyPage>
                <SysUsersPage />
              </LazyPage>
            }
          />
          <Route
            path="sysroles"
            element={
              <LazyPage>
                <SysRolesPage />
              </LazyPage>
            }
          />
          <Route
            path="sysgroups"
            element={
              <LazyPage>
                <SysGroupsPage />
              </LazyPage>
            }
          />
          <Route
            path="scheduled-jobs"
            element={
              <LazyPage>
                <ScheduledProcessesPage />
              </LazyPage>
            }
          />
          <Route
            path="access-change-tasks"
            element={
              <LazyPage>
                <AccessChangeTasksPage />
              </LazyPage>
            }
          />
          <Route
            path="access-change-tasks/:id"
            element={
              <LazyPage>
                <AccessChangeTasksPage />
              </LazyPage>
            }
          />
          <Route
            path="access-approval-policy"
            element={
              <LazyPage>
                <AccessApprovalPolicyPage />
              </LazyPage>
            }
          />
          <Route
            path="accessgovernancepolicies"
            element={
              <LazyPage>
                <AccessGovernancePoliciesPage />
              </LazyPage>
            }
          />
          <Route
            path="agile-governance"
            element={
              <LazyPage>
                <AgileOverviewPage />
              </LazyPage>
            }
          />
          <Route
            path="agile-governance/tribes"
            element={
              <LazyPage>
                <TribesPage />
              </LazyPage>
            }
          />
          <Route
            path="agile-governance/squads"
            element={
              <LazyPage>
                <SquadsPage />
              </LazyPage>
            }
          />
          <Route
            path="agile-governance/chapters"
            element={
              <LazyPage>
                <ChaptersPage />
              </LazyPage>
            }
          />
          <Route
            path="agile-governance/guilds"
            element={
              <LazyPage>
                <GuildsPage />
              </LazyPage>
            }
          />
          <Route
            path="agile-governance/roles"
            element={
              <LazyPage>
                <AgileRolesPage />
              </LazyPage>
            }
          />
          <Route
            path="agile-governance/role-configurations"
            element={
              <LazyPage>
                <AgileRoleConfigurationsPage />
              </LazyPage>
            }
          />
          <Route
            path="reports"
            element={
              <LazyPage>
                <ReportsHubPage />
              </LazyPage>
            }
          />
          <Route
            path="reports/view"
            element={
              <LazyPage>
                <ReportsCatalogPage />
              </LazyPage>
            }
          />
          <Route
            path="reportruns"
            element={
              <LazyPage>
                <ReportsHistoryPage />
              </LazyPage>
            }
          />
          <Route
            path="certification-results"
            element={<Navigate to="/certification-campaigns" replace />}
          />
          <Route
            path="certification-reports"
            element={
              <LazyPage>
                <ReportsCatalogPage />
              </LazyPage>
            }
          />
          <Route
            path="organizationunittypes"
            element={
              <LazyPage>
                <OrganizationUnitTypesPage />
              </LazyPage>
            }
          />
          <Route
            path="businessprocesses"
            element={
              <LazyPage>
                <BusinessProcessesPage />
              </LazyPage>
            }
          />
          <Route
            path="costcenters"
            element={
              <LazyPage>
                <CostCentersPage />
              </LazyPage>
            }
          />
          <Route
            path="organizationunits"
            element={
              <LazyPage>
                <OrgUnitsPage />
              </LazyPage>
            }
          />
          {/* LEGACY: las antiguas rutas CRUD genéricas de relaciones internas no se registran aquí.
            Se administran desde Persona, Aplicaciones, Roles, Certificación o Desvíos según su dominio. */}
          <Route
            path="lab/split"
            element={
              <LazyPage>
                <SplitLayoutLabPage />
              </LazyPage>
            }
          />
          <Route
            path="lab/drawer"
            element={
              <LazyPage>
                <DrawerLayoutLabPage />
              </LazyPage>
            }
          />
          <Route
            path="lab/home"
            element={
              <LazyPage>
                <LabHomePage />
              </LazyPage>
            }
          />
          <Route
            path="lab/dimensions"
            element={
              <LazyPage>
                <ScopeDimensionsLabPage />
              </LazyPage>
            }
          />
          <Route
            path="lab/dimensions/preview"
            element={
              <LazyPage>
                <CertificationPreviewLabPage />
              </LazyPage>
            }
          />
          <Route path="notifications/open" element={<EmailResourcePage />} />
          <Route path="notifications" element={<NotificationsPage />} />
          <Route path="*" element={<Navigate to="/" replace />} />
        </Route>
      </Routes>
    </TooltipProvider>
  );
}
