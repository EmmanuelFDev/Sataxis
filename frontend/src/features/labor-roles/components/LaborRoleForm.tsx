import React, { useState } from 'react';
import { Shield } from 'lucide-react';
import { UserCardIconBadge } from '@/components/svgIcon/svgIcon';
import { PageHeader } from '@/shared/ui/PageHeader/PageHeader';
import { useSplitLayout } from '@/shared/ui/SplitLayout/SplitLayoutContext';
import { Tab, Tabs } from '@/shared/ui/Tabs/Tabs';
import { TechnicalPermissionListSelector } from '@/features/catalog/TechnicalPermissionListSelector';
import { TechnicalRoleListSelector } from '@/features/catalog/TechnicalRoleListSelector';
import type { TechnicalAccessItem } from '@/features/catalog/technicalAccessTypes';
import type { GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';
import type { LaborRoleDetail, LaborRoleFormValues } from '../domain/laborRoleTypes';
import { LaborRoleGeneralTab } from './LaborRoleGeneralTab';
import { LaborRoleMetrics } from './LaborRoleMetrics';
import { LaborRoleRelationsTab } from './LaborRoleRelationsTab';
import { useResourcePermission } from '@/features/auth/AuthContext';

type LaborRoleFormTab =
  | 'general'
  | 'technical-roles'
  | 'technical-permissions'
  | 'positions'
  | 'unit-positions'
  | 'identities';

const ERROR_FIELDS_BY_TAB = {
  general: ['name', 'code', 'criticality', 'status', 'description', 'reason'],
  'technical-roles': ['technicalRoleIds', 'technicalRoles'],
  'technical-permissions': ['technicalPermissionIds', 'technicalPermissions'],
} as const;

export interface LaborRoleFormProps {
  formData: LaborRoleFormValues;
  setFormData: React.Dispatch<React.SetStateAction<LaborRoleFormValues>>;
  isEditing: boolean;
  isCreate: boolean;
  detail?: LaborRoleDetail | null;
  errors?: Record<string, string>;
  technicalRoles: TechnicalAccessItem[];
  technicalPermissions: TechnicalAccessItem[];
  onRolesChange: (items: TechnicalAccessItem[]) => void;
  onPermissionsChange: (items: TechnicalAccessItem[]) => void;
  withModal?: boolean;
  governedOperations?: GovernedOperationSummary[];
  pendingOperations?: GovernedOperationSummary[];
}

export function LaborRoleForm({
  formData,
  setFormData,
  isEditing,
  isCreate,
  detail,
  errors = {},
  technicalRoles,
  technicalPermissions,
  onRolesChange,
  onPermissionsChange,
  withModal = false,
  governedOperations,
  pendingOperations,
}: LaborRoleFormProps) {
  const [activeTab, setActiveTab] = useState<LaborRoleFormTab>('general');
  const canUpdate = useResourcePermission('LaborRole.UpdateAttributes');
  const canEditComposition = useResourcePermission('LaborRole.ChangeTechnicalComposition');
  const canReadPositions = useResourcePermission('Position.Read');
  const canReadUnits = useResourcePermission('OrganizationUnit.Read');
  const canReadPersons = useResourcePermission('Person.Read');
  const isModelLocked = Boolean(detail?.deletionPending || detail?.modelChangePending);
  const readOnly = !isEditing || isModelLocked || !canEditComposition;

  const splitLayout = useSplitLayout();
  const isFullscreen = splitLayout.isNavigatedView || splitLayout.isMaximized;

  return (
    <div className="flex flex-1 min-h-0 h-full flex-col gap-3 w-full">
      {isFullscreen && (
        <div className="shrink-0 mb-2">
          <PageHeader
            BorderBottom={false}
            className="px-4"
            title={formData.name || 'Rol laboral'}
            description="Administración de roles laborales, criticidad y composición técnica de roles y permisos."
            icon={
              <UserCardIconBadge
                icon={<Shield size={20} />}
                textColor="text-[#5088f6] p-[1px]"
                bgColor="bg-[#e4eafd]"
              />
            }
          />
        </div>
      )}
      <Tabs
        value={activeTab}
        onValueChange={(val) => setActiveTab(val as LaborRoleFormTab)}
        validationErrors={errors}
        errorFieldsByTab={ERROR_FIELDS_BY_TAB}
        className="h-full flex-1"
        contentClassName={activeTab === 'general'
          ? 'h-full flex-1 min-h-0 flex flex-col'
          : 'h-full flex-1 min-h-0 flex flex-col overflow-hidden'}
      >
        <Tab name="general" label="Datos generales">
          <div className="flex gap-4 flex-col">
            <LaborRoleGeneralTab
              formData={formData}
              setFormData={setFormData}
              isEditing={isEditing && (isCreate || canUpdate)}
              isCreate={isCreate}
              errors={errors}
            />
            {detail && (
              <LaborRoleMetrics
                detail={detail}
                governedOperations={governedOperations}
                pendingOperations={pendingOperations}
              />
            )}
          </div>
        </Tab>

        <Tab
          name="technical-roles"
          label="Roles técnicos"
        >
          <div className="flex flex-col flex-1 min-h-0 h-full overflow-hidden">
            <TechnicalRoleListSelector
              selectedItems={technicalRoles}
              onSelectionChange={onRolesChange}
              readOnly={readOnly}
              disabledIds={detail?.technicalRoleRemovalPendingIds}
              withModal={withModal}
              listMode="dual"
              maxHeight="auto"
              minHeight={0}
            />
          </div>
        </Tab>

        <Tab
          name="technical-permissions"
          label="Permisos técnicos"
        >
          <div className="flex flex-col flex-1 min-h-0 h-full overflow-hidden">
            <TechnicalPermissionListSelector
              selectedItems={technicalPermissions}
              onSelectionChange={onPermissionsChange}
              readOnly={readOnly}
              disabledIds={detail?.technicalPermissionRemovalPendingIds}
              withModal={withModal}
              listMode="dual"
              maxHeight="auto"
              minHeight={0}
            />
          </div>
        </Tab>

        <Tab name="positions" label="Posiciones" hidden={!detail?.id || !canReadPositions}>
          {detail?.id && (
            <LaborRoleRelationsTab laborRoleId={detail.id} kind="positions" />
          )}
        </Tab>

        <Tab name="unit-positions" label="Unidades–Posiciones" hidden={!detail?.id || !canReadPositions || !canReadUnits}>
          {detail?.id && (
            <LaborRoleRelationsTab laborRoleId={detail.id} kind="unit-positions" />
          )}
        </Tab>

        <Tab name="identities" label="Identidades" hidden={!detail?.id || !canReadPersons}>
          {detail?.id && (
            <LaborRoleRelationsTab laborRoleId={detail.id} kind="identities" />
          )}
        </Tab>
      </Tabs>
    </div>
  );
}
