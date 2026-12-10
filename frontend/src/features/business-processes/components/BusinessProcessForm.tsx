import { UserCardIconBadge } from '@/components/svgIcon/svgIcon';
import { Input } from '@/components/ui/input';
import { CustomSelect } from '@/components/ui/selects/CustomSelect';
import { Textarea } from '@/components/ui/textarea';
import { FormLayout } from '@/shared/ui/FormLayout';
import { PageHeader } from '@/shared/ui/PageHeader/PageHeader';
import { useSplitLayout } from '@/shared/ui/SplitLayout/SplitLayoutContext';
import { Tab, Tabs } from '@/shared/ui/Tabs/Tabs';
import { Workflow } from 'lucide-react';
import type { BusinessProcessFormProps, BusinessProcessStatus } from '../types/businessProcess.types';
import { OperationalAlerts } from '@/shared/ui/OperationalAlerts';
import { BusinessProcessRelationsTab } from './BusinessProcessRelationsTab';

export function BusinessProcessForm({
  formData,
  setFormData,
  isEditing,
  canChangeStatus = true,
  isCreate = false,
  activeTab,
  onActiveTabChange,
  governedOperations = [],
  pendingOperations,
  errors = {},
  itemId,
}: BusinessProcessFormProps) {
  const split = useSplitLayout();
  const isFullscreen = split.isNavigatedView || split.isMaximized;
  return (
    <div className="flex flex-col flex-1 min-h-0 w-full h-full">
      {isFullscreen && (
        <div className="shrink-0 mb-4">
          <PageHeader
            BorderBottom={false}
            className="px-4"
            title={formData.name || (isCreate ? 'Proceso de negocio' : 'Proceso de negocio')}
            description="Administración del catálogo de procesos de negocio"
            icon={<UserCardIconBadge icon={<Workflow size={20} />} textColor="text-[#5088f6] p-[1px]" bgColor="bg-[#e4eafd]" />}
          />
        </div>
      )}
      <Tabs
        value={activeTab}
        defaultValue="general"
        onValueChange={onActiveTabChange}
        contentClassName={activeTab === 'applications' || activeTab === 'tribes'
          ? 'overflow-hidden'
          : undefined}
      >
        <Tab name="general" label="General">
          <FormLayout>
            <FormLayout.Grid cols={2}>
              <FormLayout.Item label="Nombre" required htmlFor="business-process-name" error={errors.name}>
                <Input
                  id="business-process-name"
                  disabled={!isEditing}
                  value={formData.name}
                  error={Boolean(errors.name)}
                  placeholder="Ej: Gestión de clientes"
                  onChange={event => setFormData(previous => ({ ...previous, name: event.target.value }))}
                />
              </FormLayout.Item>
              <FormLayout.Item label="Código interno" required htmlFor="business-process-code" error={errors.code}>
                <Input
                  id="business-process-code"
                  disabled={!isEditing}
                  value={formData.code}
                  error={Boolean(errors.code)}
                  placeholder="Ej: GES-CLI"
                  onChange={event => setFormData(previous => ({ ...previous, code: event.target.value }))}
                />
              </FormLayout.Item>
            </FormLayout.Grid>
            <FormLayout.Grid cols={2}>
              <FormLayout.Item label="Estado" htmlFor="business-process-status" error={errors.status}>
                <CustomSelect
                  name="status"
                  disabled={!isEditing || !canChangeStatus}
                  value={formData.status}
                  size="full"
                  error={errors.status}
                  options={[{ value: 'Active', label: 'Activo' }, { value: 'Inactive', label: 'Inactivo' }]}
                  onChange={event => setFormData(previous => ({ ...previous, status: event.target.value as BusinessProcessStatus }))}
                />
              </FormLayout.Item>
            </FormLayout.Grid>
            <FormLayout.Item label="Descripción" htmlFor="business-process-description" error={errors.description}>
              <Textarea
                id="business-process-description"
                rows={4}
                disabled={!isEditing}
                value={formData.description}
                error={Boolean(errors.description)}
                placeholder="Describa el alcance funcional del proceso..."
                onChange={event => setFormData(previous => ({ ...previous, description: event.target.value }))}
              />
            </FormLayout.Item>
            <OperationalAlerts governedOperations={governedOperations} pendingOperations={pendingOperations} />
          </FormLayout>
        </Tab>
        <Tab name="applications" label="Aplicaciones" hidden={!itemId}>
          {itemId && (
            <BusinessProcessRelationsTab businessProcessId={itemId} kind="applications" />
          )}
        </Tab>
        <Tab name="tribes" label="Tribes" hidden={!itemId}>
          {itemId && (
            <BusinessProcessRelationsTab businessProcessId={itemId} kind="tribes" />
          )}
        </Tab>
      </Tabs>
    </div>
  );
}
