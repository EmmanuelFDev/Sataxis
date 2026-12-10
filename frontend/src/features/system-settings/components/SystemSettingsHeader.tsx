import { Settings } from "lucide-react";
import { PageHeader } from "@/shared/ui/PageHeader/PageHeader";
import type { SystemSettingsController } from "../hooks/useSystemSettings";
import { IconBadge } from "@/components/svgIcon/svgIcon";
import { SystemSettingsSearch } from "../search/SystemSettingsSearch";

export function SystemSettingsHeader({
  controller: settings,
  showSectionTabs = true,
}: {
  controller: SystemSettingsController;
  showSectionTabs?: boolean;
}) {
  const actions = !showSectionTabs
    ? <SystemSettingsSearch onSelectSection={settings.selectSection} />
    : undefined;

  return (
    <PageHeader
      BorderBottom={!showSectionTabs}
      title="Configuración"
      description="Parámetros generales, integraciones y procesos de SATAxis."
      icon={
        <IconBadge icon={<Settings size={20} />}
          textColor="text-[#5088f6] h-[32px] w-[32px] p-[1px]" bgColor="bg-[#e4eafd]"
          className="rounded-lg shrink-0" />
      }
      actions={actions}
      className="items-start"
    />
  );
}
