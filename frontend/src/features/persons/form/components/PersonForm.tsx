import React from 'react';
import { useHistoryEntryViewState } from '@/shared/hooks/useHistoryEntryViewState';
import { Users } from 'lucide-react';
import { UserCardIconBadge } from '@/components/svgIcon/svgIcon';
import { PageHeader } from '@/shared/ui/PageHeader/PageHeader';
import { useSplitLayout } from '@/shared/ui/SplitLayout/SplitLayoutContext';
import { Tab, Tabs } from '@/shared/ui/Tabs/Tabs';
import type { EntityId } from '@/shared/entityId';
import type { GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';
import { PERSON_ERROR_FIELDS_BY_TAB } from '../domain/personFormSchema';
import type { PersonFormValues, PersonTabId } from '../domain/personFormTypes';
import { formatPersonFullName } from '../domain/personPresentation';
import { PersonDataTab } from './PersonDataTab';
import { PersonOrganizationTab } from '../../organization';
import { PersonAgileTab } from '../../agile/components/PersonAgileTab';
import { PersonLaborRolesTab } from '../../labor-roles';
import { PersonAccountsTab } from '../../accounts';
import { PersonAccessTab } from '../../technical-access/components/PersonAccessTab';
import { hasActiveGovernedOperationWork } from '@/shared/governed-operations/governedOperationSchema';
import { usePersonPermissions } from '../../domain/usePersonPermissions';
import { useResourcePermission } from '@/features/auth/AuthContext';

export interface PersonFormProps {
  personId?: EntityId | null;
  formData: PersonFormValues;
  setFormData: React.Dispatch<React.SetStateAction<PersonFormValues>>;
  isEditing: boolean;
  isCreate: boolean;
  errors?: Record<string, string>;
  isDirty?: boolean;
  activeTab?: PersonTabId;
  initialTab?: PersonTabId;
  onActiveTabChange?: (tab: PersonTabId) => void;
  onSave?: () => Promise<boolean | void> | boolean | void;
  onCancel?: () => void;
  isSaving?: boolean;
  saveLabel?: string;
  cancelLabel?: string;
  showFooter?: boolean;
  governedOperations?: GovernedOperationSummary[];
  pendingOperations?: GovernedOperationSummary[];
  canApplyAccessModel?: boolean;
  canCancelAssignmentPlans?: boolean;
}

export function PersonForm({
  personId,
  formData,
  setFormData,
  isEditing,
  isCreate,
  errors = {},
  activeTab: controlledActiveTab,
  initialTab = 'data',
  onActiveTabChange: controlledOnActiveTabChange,
  onSave,
  onCancel,
  isSaving,
  saveLabel,
  cancelLabel,
  showFooter = true,
  governedOperations = [],
  pendingOperations,
  canApplyAccessModel = true,
  canCancelAssignmentPlans = false,
}: PersonFormProps) {
  const permissions = usePersonPermissions();
  const canReadAccounts = useResourcePermission('Account.Read');
  const canReadAccountRecipients = useResourcePermission('Account.ReadRecipients');
  const [internalActiveTab, setInternalActiveTab] = useHistoryEntryViewState<PersonTabId>(`person:${personId}:tab`, initialTab, !isCreate);
  const activeTab = controlledActiveTab ?? internalActiveTab;
  const onActiveTabChange = controlledOnActiveTabChange ?? setInternalActiveTab;

  const splitLayout = useSplitLayout();
  const isFullscreen = splitLayout.isNavigatedView || splitLayout.isMaximized;

  const title = isCreate
    ? 'Alta de Identidad'
    : formatPersonFullName(formData) || 'Ficha de Identidad';

  return (
    <div className="flex flex-1 min-h-0 h-full flex-col gap-3 w-full pt-0">
      {isFullscreen && (
        <div className="shrink-0 mb-2">
          <PageHeader
            BorderBottom={false}
            className="px-4"
            title={title}
            description="Administración integral de identidades, legajos, puestos, responsables y asignación de accesos."
            icon={
              <UserCardIconBadge
                icon={<Users size={20} />}
                textColor="text-[#5088f6] p-[1px]"
                bgColor="bg-[#e4eafd]"
              />
            }
          />
        </div>
      )}

      {/* Sistema canónico de Tabs */}
      <Tabs
        resetOnOpen={isCreate}
        value={activeTab}
        onValueChange={(val) => onActiveTabChange(val as PersonTabId)}
        validationErrors={errors}
        errorFieldsByTab={PERSON_ERROR_FIELDS_BY_TAB}
        className="h-full flex-1"
        contentClassName="h-full flex-1 min-h-0 flex flex-col"
      >
        <Tab name="data" label="Datos">
          <PersonDataTab
            formData={formData}
            setFormData={setFormData}
            isEditing={isEditing}
            isCreate={isCreate}
            errors={errors}
            onSave={onSave}
            onCancel={onCancel}
            isSaving={isSaving}
            saveLabel={saveLabel}
            cancelLabel={cancelLabel}
            showFooter={showFooter}
            governedOperations={governedOperations}
            pendingOperations={pendingOperations}
          />
        </Tab>

        <Tab name="organization" label="Puesto">
          <PersonOrganizationTab
            personId={personId}
            formData={formData}
            setFormData={setFormData}
            isEditing={isEditing && (!isCreate || permissions.assign)}
            isCreate={isCreate}
            enabled={Boolean(personId)}
            canCancelPlans={canCancelAssignmentPlans}
          />
        </Tab>

        <Tab name="laborRoles" label="Roles laborales adicionales">
          <PersonLaborRolesTab
            personId={personId}
            formData={formData}
            setFormData={setFormData}
            isEditing={isEditing && (!isCreate || permissions.addRole)}
            isCreate={isCreate}
            enabled={Boolean(personId)}
          />
        </Tab>

        <Tab name="agile" label="Organización Agile">
          <PersonAgileTab
            personId={personId}
            formData={formData}
            setFormData={setFormData}
            isEditing={isEditing}
            isCreate={isCreate}
            canCancelPlans={canCancelAssignmentPlans}
          />
        </Tab>

        {!isCreate && (
          <Tab name="accounts" label="Cuentas" hidden={!canReadAccounts || !canReadAccountRecipients}>
            <PersonAccountsTab
              personId={personId}
              personName={title}
              personEmployeeNumber={formData.employeeNumber}
              isEditing={isEditing}
              enabled={activeTab === 'accounts'}
            />
          </Tab>
        )}

        {!isCreate && (
          <Tab name="access" label="Roles y permisos">
            <PersonAccessTab
              personId={personId}
              personName={title}
              canEditExclusions={isEditing && permissions.manageExclusions}
              canApplyModel={canApplyAccessModel && permissions.synchronize && isEditing
                && !governedOperations.some(hasActiveGovernedOperationWork)}
              enabled={activeTab === 'access'}
            />
          </Tab>
        )}
      </Tabs>
    </div>
  );
}

export default PersonForm;
