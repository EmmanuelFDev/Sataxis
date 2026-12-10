import type { ReactNode } from 'react';
import { X } from 'lucide-react';
import { TooltipIconButton } from '@/components/TooltipIconButton';
import { Drawer, DrawerContent } from '@/components/ui/drawer';
import { DetailPanelFooter } from '@/shared/ui/SplitLayout/DetailPanelFooter';
import { Tab, Tabs } from '@/shared/ui/Tabs/Tabs';
import { Title } from '@/shared/ui/Typography';

export type ReportCenterTab = 'reports' | 'configuration';

interface ReportCenterDrawerProps {
  open: boolean;
  activeTab: ReportCenterTab;
  reportsContent: ReactNode;
  configurationContent: ReactNode;
  applying?: boolean;
  applyDisabled?: boolean;
  footerExtraActions?: ReactNode;
  onTabChange: (tab: ReportCenterTab) => void;
  onClose: () => void;
  onApply: () => void | Promise<void>;
}

export function ReportCenterDrawer({
  open,
  activeTab,
  reportsContent,
  configurationContent,
  applying = false,
  applyDisabled = false,
  footerExtraActions,
  onTabChange,
  onClose,
  onApply,
}: ReportCenterDrawerProps) {
  const configuring = activeTab === 'configuration';

  return (
    <Drawer
      open={open}
      onOpenChange={nextOpen => {
        if (!nextOpen) onClose();
      }}
      swipeDirection="right"
    >
      <DrawerContent
        style={{ width: '515px', maxWidth: '94vw' }}
        className="m-2 flex flex-col overflow-hidden rounded-2xl border border-soft bg-background p-0 shadow-2xl outline-none"
      >
        <header className="flex shrink-0 items-start justify-between px-4 pb-0 pt-4">
          <div className="flex min-w-0 flex-col">
            <Title size="lg">Centro de reportes</Title>
          </div>
          <TooltipIconButton tooltipText="Cerrar centro de reportes" onClick={onClose} className="!size-8 !p-0">
            <X className="size-4" />
          </TooltipIconButton>
        </header>

        <Tabs<ReportCenterTab>
          value={activeTab}
          onValueChange={onTabChange}
          ariaLabel="Configuración del centro de reportes"
          headerClassName="mb-0 px-4"
          contentClassName="overflow-hidden"
          tabClassName="!p-0"
        >
          <Tab name="configuration" label="Configuración" contentLayout="edge-to-edge">
            {configurationContent}
          </Tab>
          <Tab name="reports" label="Tipo de reporte" contentLayout="edge-to-edge">
            {reportsContent}
          </Tab>
        </Tabs>

        {configuring && (
          <DetailPanelFooter
            cancelLabel="Cancelar"
            saveLabel="Aplicar"
            isSaving={applying}
            disabled={applyDisabled}
            onCancel={onClose}
            onSave={() => void onApply()}
            extraActions={footerExtraActions}
          />
        )}
      </DrawerContent>
    </Drawer>
  );
}
