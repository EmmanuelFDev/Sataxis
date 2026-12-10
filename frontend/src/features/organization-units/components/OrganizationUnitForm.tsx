import { useState } from 'react';
import { Input } from '@/components/ui/input';
import { Textarea } from '@/components/ui/textarea';
import { FormLayout } from '@/shared/ui/FormLayout';
import { Tab, Tabs } from '@/shared/ui/Tabs/Tabs';
import { useSplitLayout } from '@/shared/ui/SplitLayout/SplitLayoutContext';
import type { OrganizationUnitFormProps } from '../domain/organizationUnitTypes';
import { useOrganizationUnitFormRelations } from '../hooks/useOrganizationUnitFormRelations';
import {
  OrganizationUnitParentSelect,
  OrganizationUnitResponsibleSelect,
  OrganizationUnitStatusSelect,
  OrganizationUnitTypeSelect,
} from './selectors';
import { OrganizationUnitPositionsTab } from './OrganizationUnitPositionsTab';
import { OrganizationUnitOperationalAlerts } from './OrganizationUnitOperationalAlerts';
import { summarizeOrganizationUnitPendingRelations } from '../domain/summarizeOrganizationUnitPendingRelations';
import { PageHeader } from '@/shared/ui/PageHeader/PageHeader';
import { UserCardIconBadge } from '@/components/svgIcon/svgIcon';
import { Building } from 'lucide-react';
import { OrganizationUnitChildUnitsTab } from './OrganizationUnitChildUnitsTab';
import { RelatedIdentitiesList } from '@/features/persons/shared/RelatedIdentitiesList';
import { useCatalogPermissions } from '@/features/auth/useCatalogPermissions';
import { useResourcePermission } from '@/features/auth/AuthContext';

const ERROR_FIELDS_BY_TAB = {
  general: [
    'name',
    'code',
    'organizationUnitTypeId',
    'parentOrganizationUnitId',
    'responsiblePersonId',
    'status',
    'description',
    'operationReason',
  ],
  positions: ['selectedPositionIds', 'additionalRoleIdsByPositionId'],
} as const;

export function OrganizationUnitForm({
  formData,
  setFormData,
  isEditing,
  isSaving = false,
  deletionPending = false,
  deletionTaskId,
  governedOperations,
  pendingOperations,
  itemId,
  errors = {},
  activeTab,
  onActiveTabChange,
  selectedPositionIds,
  additionalRoleIdsByPositionId,
  persistedRelationsByPositionId,
  onSelectedPositionIdsChange,
  onAdditionalRolesChange,
  onAddAdditionalRolesToPositions,
  isPositionsLoading,
  positionsError,
  positionOperationErrorsByPositionId,
  onRetryPositions,
  initialDiscoveredPositions,
  onPositionDiscovered,
  positionsListMode = 'dual',
  reasonPolicy,
}: OrganizationUnitFormProps) {
  const [internalActiveTab, setInternalActiveTab] = useState('general');
  const selectedTab = activeTab ?? internalActiveTab;
  const currentActiveTab = selectedTab === 'labor-roles' ? 'general' : selectedTab;
  const handleActiveTabChange = onActiveTabChange ?? setInternalActiveTab;
  const splitLayout = useSplitLayout();
  const relations = useOrganizationUnitFormRelations(setFormData);
  const isFullscreen = splitLayout.isNavigatedView || splitLayout.isMaximized;
  const formDisabled = !isEditing || isSaving || deletionPending;
  const permissions = useCatalogPermissions('OrganizationUnit');
  const canMove = useResourcePermission('OrganizationUnit.Move');
  const canAddPosition = useResourcePermission('OrganizationUnit.AddPosition');
  const canRemovePosition = useResourcePermission('OrganizationUnit.RemovePosition');
  const canAddRole = useResourcePermission('OrganizationUnit.AddContextualLaborRole');
  const canRemoveRole = useResourcePermission('OrganizationUnit.RemoveContextualLaborRole');
  const canReadPositions = useResourcePermission('Position.Read');
  const canReadPersons = useResourcePermission('Person.Read');
  const canReadUnitTypes = useResourcePermission('OrganizationUnitType.Read');
  const attributesDisabled = formDisabled || Boolean(itemId && !permissions.update);
  const positionsDisabled = formDisabled || !(canAddPosition || canRemovePosition || canAddRole || canRemoveRole);
  const pendingRelations = summarizeOrganizationUnitPendingRelations(
    isPositionsLoading || positionsError ? undefined : persistedRelationsByPositionId,
  );

  const generalContent = (
    <FormLayout className={isFullscreen ? 'pt-2' : undefined}>
      <FormLayout.Grid cols={2}>
        <FormLayout.Item label="Nombre" required htmlFor="organization-unit-name" error={errors.name}>
          <Input
            id="organization-unit-name"
            disabled={attributesDisabled}
            value={formData.name}
            error={Boolean(errors.name)}
            maxLength={220}
            onChange={(event) => setFormData((current) => ({ ...current, name: event.target.value }))}
            placeholder="Ej: Dirección Comercial"
          />
        </FormLayout.Item>

        <FormLayout.Item label="Código interno" required htmlFor="organization-unit-code" error={errors.code}>
          <Input
            id="organization-unit-code"
            disabled={attributesDisabled}
            value={formData.code}
            error={Boolean(errors.code)}
            maxLength={64}
            onChange={(event) => setFormData((current) => ({ ...current, code: event.target.value }))}
            placeholder="Ej: DIR-COMERCIAL"
          />
        </FormLayout.Item>
      </FormLayout.Grid>

      <FormLayout.Grid cols={2}>
        <FormLayout.Item label="Tipo de unidad" required htmlFor="organization-unit-type" error={errors.organizationUnitTypeId}>
          <OrganizationUnitTypeSelect
            disabled={attributesDisabled || !canReadUnitTypes}
            value={formData.organizationUnitTypeId}
            error={errors.organizationUnitTypeId}
            onChange={relations.setOrganizationUnitTypeId}
          />
        </FormLayout.Item>

        <FormLayout.Item label="Unidad superior" htmlFor="organization-unit-parent" error={errors.parentOrganizationUnitId}>
          <OrganizationUnitParentSelect
            disabled={formDisabled || Boolean(itemId && !canMove)}
            value={formData.parentOrganizationUnitId}
            currentUnitId={itemId}
            error={errors.parentOrganizationUnitId}
            onChange={relations.setParentOrganizationUnitId}
          />
        </FormLayout.Item>
      </FormLayout.Grid>

      <FormLayout.Grid cols={2}>
        <FormLayout.Item label="Responsable" htmlFor="organization-unit-responsible" error={errors.responsiblePersonId}>
          <OrganizationUnitResponsibleSelect
            value={formData.responsiblePersonId}
            disabled={attributesDisabled || !canReadPersons}
            error={errors.responsiblePersonId}
            onChange={relations.setResponsiblePersonId}
          />
        </FormLayout.Item>

        <FormLayout.Item label="Estado" htmlFor="organization-unit-status" error={errors.status}>
          <OrganizationUnitStatusSelect
            disabled={formDisabled || Boolean(itemId && !permissions.activate && !permissions.deactivate)}
            value={formData.status}
            error={errors.status}
            onChange={status => {
              if (!itemId || (status === 'Active' ? permissions.activate : permissions.deactivate)) {
                relations.setStatus(status);
              }
            }}
          />
        </FormLayout.Item>
      </FormLayout.Grid>

      <FormLayout.Item label="Descripción" htmlFor="organization-unit-description" error={errors.description}>
        <Textarea
          id="organization-unit-description"
          disabled={attributesDisabled}
          value={formData.description}
          error={Boolean(errors.description)}
          maxLength={1000}
          rows={4}
          onChange={(event) => setFormData((current) => ({ ...current, description: event.target.value }))}
          placeholder="Describí el propósito y alcance de la unidad."
        />
      </FormLayout.Item>
      {isEditing && reasonPolicy === null && <p className="text-sm text-secondary-color">No se pudo consultar la regla de Motivo. No se puede guardar hasta resolverlo.</p>}
      <OrganizationUnitOperationalAlerts
        deletionPending={deletionPending}
        deletionTaskId={deletionTaskId}
        governedOperations={governedOperations}
        pendingOperations={pendingOperations}
        {...pendingRelations}
      />
    </FormLayout>
  );

  const positionTransfers = {
    add: (positionId: string) => !positionsDisabled && (canAddPosition || Boolean(persistedRelationsByPositionId?.[positionId])),
    remove: (positionId: string) => !positionsDisabled && (canRemovePosition || !persistedRelationsByPositionId?.[positionId]),
  };
  const laborRoleTransfers = (positionId: string) => {
    const originalRoles = persistedRelationsByPositionId?.[positionId]?.laborRoleIds ?? [];
    return {
      add: (roleId: string) => !positionsDisabled && (canAddRole || originalRoles.includes(roleId)),
      remove: (roleId: string) => !positionsDisabled && (canRemoveRole || !originalRoles.includes(roleId)),
    };
  };
  const positionsContent = (
    <OrganizationUnitPositionsTab
      selectedPositionIds={selectedPositionIds ?? []}
      additionalRoleIdsByPositionId={additionalRoleIdsByPositionId ?? {}}
      persistedRelationsByPositionId={persistedRelationsByPositionId}
      listMode={positionsListMode}
      disabled={positionsDisabled}
      readOnly={positionsDisabled}
      positionTransfers={positionTransfers}
      laborRoleTransfers={laborRoleTransfers}
      canEditAdditionalRoles={!positionsDisabled && (canAddRole || canRemoveRole)}
      isLoading={isPositionsLoading}
      error={positionsError}
      operationErrorsByPositionId={positionOperationErrorsByPositionId}
      onRetry={onRetryPositions}
      onSelectedPositionIdsChange={ids => {
        const current = selectedPositionIds ?? [];
        onSelectedPositionIdsChange?.([
          ...current.filter(id => !positionTransfers.remove(id) || ids.includes(id)),
          ...ids.filter(id => positionTransfers.add(id) && !current.includes(id)),
        ]);
      }}
      onAdditionalRolesChange={(positionId, ids) => {
        const current = additionalRoleIdsByPositionId?.[positionId] ?? [];
        const transfers = laborRoleTransfers(positionId);
        onAdditionalRolesChange?.(positionId, [
          ...current.filter(id => !transfers.remove(id) || ids.includes(id)),
          ...ids.filter(id => transfers.add(id) && !current.includes(id)),
        ]);
      }}
      onAddAdditionalRolesToPositions={canAddRole ? onAddAdditionalRolesToPositions : undefined}
      initialDiscoveredPositions={initialDiscoveredPositions}
      onPositionDiscovered={onPositionDiscovered}
    />
  );
  const isListTab = [
    'positions',
    'child-units',
    'identities',
  ].includes(currentActiveTab);

  return (
    <div className="flex flex-col flex-1 min-h-0 w-full h-full">
      {isFullscreen ? (
        <div className="shrink-0 mb-2">
          <PageHeader
            BorderBottom={false}
            className="px-4"
            title={formData.name || 'Unidad organizativa'}
            description="Estructura jerárquica y identidad responsable de la unidad."
            icon={
              <UserCardIconBadge
                icon={<Building size={20} />}
                textColor="text-[#5088f6] p-[1px]"
                bgColor="bg-[#e4eafd]"
              />
            }
          />
        </div>
      ) : null}

      <Tabs
        value={currentActiveTab}
        defaultValue="general"
        onValueChange={handleActiveTabChange}
        alwaysShowHeader
        validationErrors={errors}
        errorFieldsByTab={ERROR_FIELDS_BY_TAB}
        className="h-full flex-1"
        contentClassName={isListTab ? 'h-full flex-1 min-h-0 flex flex-col overflow-hidden' : 'h-full flex-1 min-h-0 flex flex-col'}
      >
        <Tab name="general" label="General">
          {generalContent}
        </Tab>
        <Tab name="positions" label="Posiciones" hidden={!canReadPositions}>
          {positionsContent}
        </Tab>
        <Tab name="child-units" label="Unidades dependientes" hidden={!itemId}>
          {itemId && <OrganizationUnitChildUnitsTab organizationUnitId={itemId} />}
        </Tab>
        <Tab name="identities" label="Identidades" hidden={!itemId || !canReadPersons}>
          {itemId && (
            <RelatedIdentitiesList
              scope={{ kind: 'organizationUnit', id: itemId }}
              subtitle="Solo lectura. Consulta las Identidades vigentes, programadas e históricas de esta Unidad, con Posición y vigencia."
            />
          )}
        </Tab>
      </Tabs>
    </div>
  );
}
