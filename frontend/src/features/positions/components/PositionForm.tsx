import React, { useState } from 'react';
import { BriefcaseBusiness } from 'lucide-react';
import { UserCardIconBadge } from '@/components/svgIcon/svgIcon';
import { PageHeader } from '@/shared/ui/PageHeader/PageHeader';
import { useSplitLayout } from '@/shared/ui/SplitLayout/SplitLayoutContext';
import { Tab, Tabs } from '@/shared/ui/Tabs/Tabs';
import type {
  PositionFormValues,
  PositionLaborRoleLookupItem,
} from '../domain/types/positionTypes';
import { PositionGeneralTab } from './PositionGeneralTab';
import { PositionLaborRolesTab } from './PositionLaborRolesTab';
import { PositionMetrics } from './PositionMetrics';
import type { GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';
import type { EntityId } from '@/shared/entityId';
import { RelatedIdentitiesList } from '@/features/persons/shared/RelatedIdentitiesList';
import { OrganizationUnitPositionRelationsList } from '@/features/organization-unit-positions';

type PositionFormTab = 'general' | 'laborRoles' | 'organizationUnits' | 'identities';

const ERROR_FIELDS_BY_TAB = {
  general: ['name', 'code', 'criticality', 'status', 'responsiblePersonId', 'description', 'reason'],
  laborRoles: ['laborRoleIds', 'laborRoles'],
} as const;

export interface PositionFormProps {
  formData: PositionFormValues;
  setFormData: React.Dispatch<React.SetStateAction<PositionFormValues>>;
  isEditing: boolean;
  isCreate: boolean;
  canEditAttributes?: boolean;
  canActivate?: boolean;
  canDeactivate?: boolean;
  canAddLaborRole?: boolean;
  canRemoveLaborRole?: boolean;
  baselineRoleIds?: string[];
  baselineStatus?: string;
  errors?: Record<string, string>;
  laborRoles?: PositionLaborRoleLookupItem[];
  onLaborRolesChange?: (roles: PositionLaborRoleLookupItem[]) => void;
  impactedPeople?: number;
  pendingChanges?: number;
  deletionPending?: boolean;
  deletionTaskId?: string | null;
  isDirty?: boolean;
  governedOperations?: GovernedOperationSummary[];
  pendingOperations?: GovernedOperationSummary[];
  itemId?: EntityId;
  activeTab?: PositionFormTab;
  onActiveTabChange?: (tab: PositionFormTab) => void;
  onPendingWarning?: (message: string) => void;
  reasonPolicy?: { mode: 'Hidden' | 'Optional' | 'Required'; requiredByApproval: boolean } | null;
}

export function PositionForm({
  formData,
  setFormData,
  isEditing,
  isCreate,
  canEditAttributes = true,
  canActivate = true,
  canDeactivate = true,
  canAddLaborRole = true,
  canRemoveLaborRole = true,
  baselineRoleIds,
  baselineStatus,
  errors = {},
  laborRoles = [],
  impactedPeople = 0,
  pendingChanges = 0,
  deletionPending = false,
  deletionTaskId,
  isDirty,
  governedOperations = [],
  pendingOperations,
  itemId,
  activeTab: controlledActiveTab,
  onActiveTabChange: controlledOnActiveTabChange,
  onPendingWarning,
  reasonPolicy,
}: PositionFormProps) {
  const [internalActiveTab, setInternalActiveTab] = useState<PositionFormTab>('general');
  const activeTab = controlledActiveTab ?? internalActiveTab;
  const onActiveTabChange = controlledOnActiveTabChange ?? setInternalActiveTab;

  const splitLayout = useSplitLayout();
  const isFullscreen = splitLayout.isNavigatedView || splitLayout.isMaximized;

  const pendingRoleRemovalsCount = laborRoles.filter((item) => item.deletionPending).length;

  const handleRoleIdsUpdated = (ids: string[]) => {
    setFormData(prev => {
      const baseline = baselineRoleIds ?? prev.laborRoleIds;
      if (!canAddLaborRole && ids.some(id => !baseline.includes(id))) return prev;
      if (!canRemoveLaborRole && baseline.some(id => !ids.includes(id))) return prev;
      return { ...prev, laborRoleIds: ids };
    });
  };

  return (
    <div className="flex flex-1 min-h-0 h-full flex-col gap-3 w-full pt-0">
      {isFullscreen && (
        <div className="shrink-0 mb-2">
          <PageHeader
            BorderBottom={false}
            className="px-4"
            title={formData.name || 'Posición laboral'}
            description="Administración de cargos, criticidad y composición de roles laborales."
            icon={
              <UserCardIconBadge
                icon={<BriefcaseBusiness size={20} />}
                textColor="text-[#5088f6] p-[1px]"
                bgColor="bg-[#e4eafd]"
              />
            }
          />
        </div>
      )}

      {/* Sistema canónico de Tabs */}
      <Tabs
        value={activeTab}
        onValueChange={(val) => onActiveTabChange(val as PositionFormTab)}
        validationErrors={errors}
        errorFieldsByTab={ERROR_FIELDS_BY_TAB}
        className="h-full flex-1"
        contentClassName={activeTab === 'general'
          ? 'h-full flex-1 min-h-0 flex flex-col'
          : 'h-full flex-1 min-h-0 flex flex-col overflow-hidden'}
      >
        <Tab name="general" label="Datos generales">
          <div className='flex gap-4 flex-col'>
            <PositionGeneralTab
              formData={formData}
              setFormData={setFormData}
              isEditing={isEditing}
              canEditAttributes={canEditAttributes}
              canActivate={canActivate}
              canDeactivate={canDeactivate}
              baselineStatus={baselineStatus}
              isCreate={isCreate}
              errors={errors}
              reasonPolicy={reasonPolicy}
            />
            {/* Alertas y métricas de la posición */}
            <PositionMetrics
              impactedPeople={impactedPeople}
              pendingChanges={pendingChanges}
              pendingRoleRemovalsCount={pendingRoleRemovalsCount}
              deletionPending={deletionPending}
              deletionTaskId={deletionTaskId}
              isDirty={isDirty}
              governedOperations={governedOperations}
              pendingOperations={pendingOperations}
            />

          </div>
        </Tab>
        <Tab name="laborRoles" label={`Roles Laborales`}>
          <PositionLaborRolesTab
            selectedRoleIds={formData.laborRoleIds}
            onChange={handleRoleIdsUpdated}
            disabled={!isEditing || (!canAddLaborRole && !canRemoveLaborRole)}
            transferPermissions={{
              add: id => isEditing && (canAddLaborRole || baselineRoleIds?.includes(id) === true),
              remove: id => isEditing && (canRemoveLaborRole || baselineRoleIds?.includes(id) === false),
            }}
            onPendingWarning={onPendingWarning}
            pendingRoles={laborRoles}
          />
        </Tab>
        <Tab name="organizationUnits" label="Unidades organizativas" hidden={isCreate || !itemId}>
          {itemId && (
            <OrganizationUnitPositionRelationsList
              scope={{ kind: 'position', id: itemId }}
              title="Unidades organizativas"
              subtitle="Solo lectura. Muestra dónde está habilitada esta Posición y sus Roles laborales específicos en cada Unidad."
            />
          )}
        </Tab>
        <Tab name="identities" label="Identidades" hidden={isCreate || !itemId}>
          {itemId && (
            <RelatedIdentitiesList
              scope={{ kind: 'position', id: itemId }}
              subtitle="Solo lectura. Consulta las Identidades vigentes, programadas e históricas de esta Posición, con Unidad y vigencia."
            />
          )}
        </Tab>
      </Tabs>

    </div>
  );
}
