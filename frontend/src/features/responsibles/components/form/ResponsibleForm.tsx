import { UserCardIconBadge } from '@/components/svgIcon/svgIcon';
import { PageHeader } from '@/shared/ui/PageHeader/PageHeader';
import { useSplitLayout } from '@/shared/ui/SplitLayout/SplitLayoutContext';
import { Tab, Tabs } from '@/shared/ui/Tabs/Tabs';
import { Users } from 'lucide-react';
import type { Dispatch, SetStateAction } from 'react';
import type { ResponsibleRow } from '../../domain/types/responsibleTypes';
import type { ResponsibleFormState } from '../../hooks/useResponsibleEditForm';
import { ResponsibleGeneralTab } from './tabs/ResponsibleGeneralTab';

export interface ResponsibleFormProps {
  row: ResponsibleRow;
  formData: ResponsibleFormState;
  setFormData: Dispatch<SetStateAction<ResponsibleFormState>>;
  isEditing: boolean;
  activeTab: string;
  onActiveTabChange: (tab: string) => void;
  errors?: Record<string, string>;
}

export function ResponsibleForm({
  row,
  formData,
  setFormData,
  isEditing,
  activeTab,
  onActiveTabChange,
  errors,
}: ResponsibleFormProps) {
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
            title={row.objectName}
            description="Administración y asignación de responsables sobre recursos corporativos"
            eyebrow={
              <UserCardIconBadge
                icon={<Users size={16} />}
                textColor="text-[#5088f6] p-[1px]"
                bgColor="bg-[#e4eafd]"
              />
            }
          />
        </div>
      )}

      <Tabs value={activeTab} defaultValue="general" onValueChange={onActiveTabChange}>
        <Tab name="general" label="General">
          <ResponsibleGeneralTab
            row={row}
            formData={formData}
            setFormData={setFormData}
            isEditing={isEditing}
            errors={errors}
          />
        </Tab>
      </Tabs>
    </div>
  );
}
