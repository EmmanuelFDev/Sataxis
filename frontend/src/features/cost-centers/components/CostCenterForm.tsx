import { UserCardIconBadge } from '@/components/svgIcon/svgIcon';
import { Input } from '@/components/ui/input';
import { CustomSelect } from '@/components/ui/selects/CustomSelect';
import { FormLayout } from '@/shared/ui/FormLayout';
import { PageHeader } from '@/shared/ui/PageHeader/PageHeader';
import { useSplitLayout } from '@/shared/ui/SplitLayout/SplitLayoutContext';
import { Tab, Tabs } from '@/shared/ui/Tabs/Tabs';
import { Landmark } from 'lucide-react';
import { useState } from 'react';
import type {
  CostCenterFormProps,
  CostCenterStatus,
} from '../domain/costCenterTypes';
import { CostCenterOperationalAlerts } from './CostCenterOperationalAlerts';
import { CostCenterIdentitiesTab } from './CostCenterIdentitiesTab';

const ERROR_FIELDS_BY_TAB = {
  general: ['name', 'code', 'status'],
} as const;

export function CostCenterForm({
  formData,
  setFormData,
  isEditing,
  canChangeStatus = true,
  isSaving = false,
  deletionPending = false,
  deletionTaskId,
  governedOperations,
  pendingOperations,
  errors = {},
  activeTab,
  onActiveTabChange,
  itemId,
  reasonPolicy,
}: CostCenterFormProps) {
  const splitLayout = useSplitLayout();
  const isFullscreen = splitLayout.isNavigatedView || splitLayout.isMaximized;

  const [internalTab, setInternalTab] = useState('general');
  const currentActiveTab = activeTab ?? internalTab;

  const handleTabChange = (tab: string) => {
    setInternalTab(tab);
    onActiveTabChange?.(tab);
  };
  const formContent = (
    <FormLayout className={isFullscreen ? 'pt-2' : undefined}>
      <FormLayout.Grid cols={2}>
        <FormLayout.Item
          label="Nombre"
          required
          htmlFor="cost-center-name"
          error={errors.name}
        >
          <Input
            id="cost-center-name"
            disabled={!isEditing || isSaving}
            value={formData.name}
            error={Boolean(errors.name)}
            maxLength={160}
            onChange={(event) =>
              setFormData((current) => ({
                ...current,
                name: event.target.value,
              }))
            }
            placeholder="Ej: Operaciones comerciales"
          />
        </FormLayout.Item>

        <FormLayout.Item
          label="Código interno"
          required
          htmlFor="cost-center-code"
          error={errors.code}
        >
          <Input
            id="cost-center-code"
            disabled={!isEditing || isSaving}
            value={formData.code}
            error={Boolean(errors.code)}
            maxLength={64}
            onChange={(event) =>
              setFormData((current) => ({
                ...current,
                code: event.target.value,
              }))
            }
            placeholder="Ej: CC-OPERACIONES"
          />
        </FormLayout.Item>
      </FormLayout.Grid>

      {isEditing && reasonPolicy === null && <p className="text-sm text-secondary-color">No se pudo consultar la regla de Motivo. No se puede guardar hasta resolverlo.</p>}

      <FormLayout.Grid cols={2}>
        <FormLayout.Item
          label="Estado"
          htmlFor="cost-center-status"
          error={errors.status}
        >
          <CustomSelect
            name="status"
            disabled={!isEditing || isSaving || !canChangeStatus}
            value={formData.status}
            size="full"
            error={errors.status}
            options={[
              { value: 'Active', label: 'Activo' },
              { value: 'Inactive', label: 'Inactivo' },
            ]}
            onChange={(event) =>
              setFormData((current) => ({
                ...current,
                status: event.target.value as CostCenterStatus,
              }))
            }
          />
        </FormLayout.Item>
      </FormLayout.Grid>

      <CostCenterOperationalAlerts
        deletionPending={deletionPending}
        deletionTaskId={deletionTaskId}
        governedOperations={governedOperations}
        pendingOperations={pendingOperations}
      />
    </FormLayout>
  );
  return (
    <div className="flex flex-col flex-1 min-h-0 w-full h-full">
      {isFullscreen && (
        <div className="shrink-0 mb-2">
          <PageHeader
            BorderBottom={false}
            className='px-4'
            title={formData.name || 'Centro de costo'}
            description="Clasificación organizacional de identidades."
            icon={
              <UserCardIconBadge
                icon={<Landmark size={20} />}
                textColor="text-[#5088f6] p-[1px]"
                bgColor="bg-[#e4eafd]"
              />
            }
          />
        </div>
      )}

      <Tabs
        value={currentActiveTab}
        defaultValue="general"
        onValueChange={handleTabChange}
        validationErrors={errors}
        errorFieldsByTab={ERROR_FIELDS_BY_TAB}
        contentClassName={currentActiveTab === 'identities' ? 'overflow-hidden' : undefined}
      >
        <Tab name="general" label="General">
          {formContent}
        </Tab>
        <Tab name="identities" label="Identidades" hidden={!itemId}>
          {itemId && <CostCenterIdentitiesTab costCenterId={itemId} />}
        </Tab>
      </Tabs>
    </div>
  );
}
