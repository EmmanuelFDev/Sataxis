import { Suspense, lazy } from "react";
import { Loader2 } from "lucide-react";
import type { SystemSettingsController } from "../hooks/useSystemSettings";
import { FormLayout } from "@/shared/ui/FormLayout/FormLayout";
import { ScrollMask } from "@/shared/ui/ScrollMask";
import { SystemSettingsNavigation } from "./SystemSettingsNavigation";
const SystemSettingsAccessSection = lazy(() =>
  import("./SystemSettingsAccessSection").then((m) => ({ default: m.SystemSettingsAccessSection }))
);
const SystemSettingsDirectorySection = lazy(() =>
  import("./SystemSettingsDirectorySection").then((m) => ({ default: m.SystemSettingsDirectorySection }))
);
const SystemSettingsWorkerSection = lazy(() =>
  import("./SystemSettingsWorkerSection").then((m) => ({ default: m.SystemSettingsWorkerSection }))
);
const SystemSettingsProcessAccountsSection = lazy(() =>
  import("./SystemSettingsProcessAccountsSection").then((m) => ({ default: m.SystemSettingsProcessAccountsSection }))
);
const SystemSettingsNotificationCenterSection = lazy(() =>
  import("./SystemSettingsNotificationCenterSection").then((m) => ({ default: m.SystemSettingsNotificationCenterSection }))
);
const SystemSettingsMailSection = lazy(() =>
  import("./SystemSettingsMailSection").then((m) => ({ default: m.SystemSettingsMailSection }))
);
const SystemSettingsTemplatesSection = lazy(() =>
  import("./SystemSettingsTemplatesSection").then((m) => ({ default: m.SystemSettingsTemplatesSection }))
);
const SystemSettingsDemoSection = lazy(() =>
  import("./SystemSettingsDemoSection").then((m) => ({ default: m.SystemSettingsDemoSection }))
);
const SystemSettingsGovernanceSection = lazy(() =>
  import("./SystemSettingsGovernanceSection").then((m) => ({ default: m.SystemSettingsGovernanceSection }))
);

export function SystemSettingsContent({
  controller: settings,
  showSectionTabs = true,
}: {
  controller: SystemSettingsController;
  showSectionTabs?: boolean;
}) {
  const sectionReadOnly =
    (settings.activeSection === 'directory' && !settings.canManageDirectory)
    || (settings.activeSection === 'templates' && !settings.canManageMail)
    || (settings.activeSection === 'demo' && !settings.canManageTestData);
  return (
    <div className="flex min-h-0 flex-1 flex-col overflow-hidden">
      {showSectionTabs && <SystemSettingsNavigation items={settings.navigation} activeSection={settings.activeSection} onSelect={settings.selectSection} />}
      <main className="min-h-0 flex-1 overflow-hidden">
        <ScrollMask
          direction="vertical"
          fadeEdges="both"
          fadeSize="24px"
          dynamic
          hideScrollbar={false}
          height="100%"
          className="systemSettingsContent sataxis-custom-scrollbar"
          contentClassName="min-h-full"
        >
          <FormLayout className="systemSettingsForm min-h-full w-full px-0 py-4">
            <fieldset disabled={settings.busyAction !== null || sectionReadOnly} className="min-w-0 flex flex-col gap-6">
              <Suspense
                fallback={
                  <div className="flex min-h-[320px] w-full items-center justify-center text-secondary-color">
                    <Loader2 className="w-8 h-8 animate-spin text-secondary-color" />
                  </div>
                }
              >
                {settings.activeSection === "access" && <SystemSettingsAccessSection value={settings.value} setValue={settings.setValue} setBoolean={settings.setBoolean} />}
                {settings.activeSection === "directory" && <SystemSettingsDirectorySection value={settings.value} setValue={settings.setValue} setBoolean={settings.setBoolean} status={settings.snapshot?.externalDirectory} busyAction={settings.busyAction} canManage={settings.canManageDirectory} onTestDirectory={settings.testDirectory} />}
                {settings.activeSection === "worker" && settings.workerDraft && <SystemSettingsWorkerSection
                  workerDraft={settings.workerDraft}
                  enabledQueues={settings.enabledQueues}
                  totalConcurrency={settings.totalConcurrency}
                  updateWorkerField={settings.updateWorkerField}
                  updateQueue={settings.updateQueue}
                  busyAction={settings.busyAction}
                  workerReasonMode={settings.workerReasonMode}
                  workerReasons={settings.workerReasons}
                  setWorkerReason={settings.setWorkerReason}
                  runWorkerAction={settings.runWorkerAction}
                />}
                {settings.activeSection === "processAccounts" && <SystemSettingsProcessAccountsSection processIdentities={settings.processIdentities} onCopyCommand={settings.copyProcessAccountCommand} />}
                {settings.activeSection === 'notifications' && <div className="settingsSectionStack">
                  <SystemSettingsNotificationCenterSection settings={settings.notificationSettings} disabled={settings.busyAction !== null} />
                  <fieldset disabled={!settings.canManageMail}>
                  <SystemSettingsMailSection value={settings.value} hasStoredValue={settings.hasStoredValue} setValue={settings.setValue} setBoolean={settings.setBoolean} mailRecipient={settings.mailRecipient} setMailRecipient={settings.setMailRecipient} busyAction={settings.busyAction} onTestMail={settings.testMail} />
                  </fieldset>
                </div>}
                {settings.activeSection === "templates" && <SystemSettingsTemplatesSection value={settings.value} setValue={settings.setValue} selectedTemplate={settings.selectedTemplate} setSelectedTemplate={settings.setSelectedTemplate} />}
                {settings.activeSection === "demo" && <SystemSettingsDemoSection demo={settings.demo} busyAction={settings.busyAction} importsQueueEnabled={settings.importsQueueEnabled} runDemoAction={settings.runDemoAction} onOpenWorkerSettings={settings.canOpenWorkerSection ? settings.openWorkerSettings : undefined} onRequestRemove={settings.requestDemoRemoval} onRequestResetDatabase={settings.requestResetDatabase}
                  sets={settings.testDataSetsQuery.data ?? []} setsLoading={settings.testDataSetsQuery.isFetching} setsError={settings.testDataSetsQuery.error}
                  selectedSetIdentifier={settings.selectedTestDataSetIdentifier} onSelectSet={settings.selectTestDataSet} />}
                {settings.activeSection === "governance" && <SystemSettingsGovernanceSection value={settings.value} setValue={settings.setValue} />}
              </Suspense>
            </fieldset>
          </FormLayout>
        </ScrollMask>
      </main>
    </div>
  );
}

