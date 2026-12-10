import type { LucideIcon } from "lucide-react";
import { Tab, Tabs } from "@/shared/ui/Tabs/Tabs";
import type { ConfigurationSectionId } from "../../configuration/configurationTypes";
import { SystemSettingsSearch } from "../search/SystemSettingsSearch";

interface SettingsNavigationItem {
  id: ConfigurationSectionId;
  label: string;
  description: string;
  icon: LucideIcon;
}

interface SystemSettingsNavigationProps {
  items: SettingsNavigationItem[];
  activeSection: ConfigurationSectionId;
  onSelect: (section: ConfigurationSectionId) => void;
}

export function SystemSettingsNavigation({ items, activeSection, onSelect }: SystemSettingsNavigationProps) {
  return (
    <div className="flex w-full flex-col gap-2" aria-label="Secciones de configuración">
      <Tabs
        value={activeSection}
        onValueChange={onSelect}
        alwaysShowHeader
        ariaLabel="Secciones de configuración"
        className="flex-none"
        headerClassName="mb-0 px-2"
        contentClassName="hidden"
        headerRightSlot={<SystemSettingsSearch onSelectSection={onSelect} />}
      >
        {items.map(item => (
          <Tab key={item.id} name={item.id} label={item.label} title={item.description}>
            {null}
          </Tab>
        ))}
      </Tabs>
    </div>
  );
}
