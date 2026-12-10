import { UserCardIconBadge } from '@/components/svgIcon/svgIcon';
import { PageHeader } from '@/shared/ui/PageHeader/PageHeader';
import { useSplitLayout } from '@/shared/ui/SplitLayout/SplitLayoutContext';
import { Tab, Tabs } from '@/shared/ui/Tabs/Tabs';
import { Layers } from 'lucide-react';
import type { OrganizationUnitTypeFormProps } from '../../types/organizationUnitType.types';
import { OrganizationUnitTypeGeneralTab } from './tabs/OrganizationUnitTypeGeneralTab';
import { OrganizationUnitTypeUnitsTab } from './tabs/OrganizationUnitTypeUnitsTab';
import { OperationalAlerts } from '@/shared/ui/OperationalAlerts';

export function OrganizationUnitTypeForm({
  formData,
  setFormData,
  isEditing,
  canChangeStatus,
  isCreate = false,
  itemId,
  activeTab,
  onActiveTabChange,
  governedOperations = [],
  pendingOperations,
  errors,
  reasonPolicy,
}: OrganizationUnitTypeFormProps) {
  const splitCtx = useSplitLayout();
  const isFullscreen = splitCtx.isNavigatedView || splitCtx.isMaximized;

  return (
    <div className="flex flex-col flex-1 min-h-0 w-full h-full">
      {/* En pantalla completa / navegada, mostramos el encabezado PageHeader con icono */}
      {isFullscreen && (
        <div className="shrink-0 mb-4">
          <PageHeader
            BorderBottom={false}
            className="px-4"
            title={formData.name || (isCreate ? 'Tipo de unidad' : 'Tipo de unidad')}
            description="Administración de clasificaciones de unidades para el organigrama"
            icon={
              <UserCardIconBadge
                icon={<Layers size={20} />}
                textColor="text-[#5088f6] p-[1px]"
                bgColor="bg-[#e4eafd]"
              />
            }
          />
        </div>
      )}

      <Tabs
        value={activeTab}
        defaultValue="general"
        onValueChange={onActiveTabChange}
        contentClassName={activeTab === 'organization-units' ? 'overflow-hidden' : undefined}
      >
        <Tab name="general" label="General">
          <div className="flex flex-col gap-4">
            <OrganizationUnitTypeGeneralTab
              formData={formData}
              setFormData={setFormData}
              isEditing={isEditing}
              canChangeStatus={canChangeStatus}
              errors={errors}
              reasonPolicy={reasonPolicy}
            />
            <OperationalAlerts governedOperations={governedOperations} pendingOperations={pendingOperations} />
          </div>
        </Tab>
        <Tab
          name="organization-units"
          label="Unidades organizativas"
          hidden={isCreate || !itemId}
        >
          {itemId && (
            <OrganizationUnitTypeUnitsTab
              organizationUnitTypeId={itemId}
              organizationUnitTypeName={formData.name || 'Tipo de unidad'}
            />
          )}
        </Tab>
      </Tabs>
    </div>
  );
}
