import { useResourcePermission } from '@/features/auth/AuthContext';
import { Loader2 } from "lucide-react";
import { SystemSettingsContent } from "../components/SystemSettingsContent";
import { SystemSettingsDialogs } from "../components/SystemSettingsDialogs";
import { SystemSettingsHeader } from "../components/SystemSettingsHeader";
import { SystemSettingsFooter } from "../components/SystemSettingsFooter";
import { SystemSettingsLoadError } from "../components/SystemSettingsLoadError";
import { useSystemSettings } from "../hooks/useSystemSettings";
import { PageContainer } from "@/shared/ui/PageContainer/PageContainer";
import { BreadcrumbActions } from "@/shared/ui/Breadcrumbs/Breadcrumbs";
import { RefreshButton } from "@/shared/ui/Buttons/RefreshButton";
import "./SystemSettingsPage.css";

export function SystemSettingsPage() {
  const canRead = useResourcePermission('Configuration.Read');
  return canRead ? <AuthorizedSystemSettingsPage /> : (
    <PageContainer><p className="p-4 text-secondary-color">No tenés permiso para consultar la configuración.</p></PageContainer>
  );
}

function AuthorizedSystemSettingsPage() {
  const settings = useSystemSettings();
  const showSectionTabs = true;
  if (settings.snapshotQuery.isLoading && !settings.snapshot) {
    return (
      <PageContainer className="systemSettingsPage gap-3 overflow-hidden">
        <div className="flex-1 h-full w-full flex items-center justify-center text-secondary-color select-none">
          <Loader2 className="w-8 h-8 animate-spin text-secondary-color" />
        </div>
      </PageContainer>
    );
  }
  if (settings.snapshotQuery.isError && !settings.snapshot) return <SystemSettingsLoadError error={settings.snapshotQuery.error} onRetry={() => void settings.snapshotQuery.refetch()} />;

  return (
    <PageContainer className="systemSettingsPage gap-3 overflow-hidden">
      <BreadcrumbActions>
        <RefreshButton onRefresh={() => void settings.refreshConfiguration()} loading={settings.snapshotQuery.isFetching || settings.notificationSettings.query.isFetching} disabled={settings.busyAction !== null} label="Actualizar configuración" />
      </BreadcrumbActions>
      <SystemSettingsHeader controller={settings} showSectionTabs={showSectionTabs} />
      <SystemSettingsContent controller={settings} showSectionTabs={showSectionTabs} />
      <SystemSettingsFooter controller={settings} />
      <SystemSettingsDialogs controller={settings} />
    </PageContainer>
  );
}
