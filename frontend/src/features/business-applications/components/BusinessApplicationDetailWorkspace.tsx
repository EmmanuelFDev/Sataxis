import { ApplicationConnectorsSelector } from './ApplicationConnectorsSelector';
import { Link, useNavigate } from 'react-router-dom';
import { useCallback, useContext, useEffect, useRef, useState } from 'react';
import { SplitLayoutContext } from '@/shared/ui/SplitLayout/SplitLayoutContext';
import { confirmDiscardUnsavedChanges } from '@/shared/forms/confirmDiscardUnsavedChanges';
import { isDeepEqual } from '@/shared/utils/isDeepEqual';
import { TechnicalPermissionsTab, TechnicalRolesTab } from './BusinessApplicationDetailPanels';
import { EditableDetailPanel } from '@/shared/ui/SplitLayout/EditableDetailPanel';
import { ApplicationGeneralFields } from './ApplicationGeneralFields';
import { ApplicationResponsibleFields } from './ApplicationResponsibleFields';
import { BusinessProcessDualListSelector } from '@/features/business-processes';
import { Tab, Tabs } from '@/shared/ui/Tabs/Tabs';
import { OperationalAlerts } from '@/shared/ui/OperationalAlerts';
import { FormLayout } from '@/shared/ui/FormLayout/FormLayout';
import { useBusinessApplications } from '../context/BusinessApplicationsContext';
import { governedOperationsOf, governedWorkActiveOf, pendingOperationsOf, stateChangePendingOf, stateChangeTaskIdOf } from '../domain/businessApplicationModel';
import { hasVisibleGovernedOperation } from '@/shared/governed-operations/governedOperationSchema';
import { accessModelChangeTaskNavigation } from '@/features/access-change-tasks/domain/accessChangeTasksNavigation';
import { TechnicalRelationsTab } from '@/features/technical-relations';
import { FullscreenFormHeader } from '@/shared/ui/FullscreenFormHeader';
import { AppWindow } from 'lucide-react';

export function BusinessApplicationDetailWorkspace() {
  const {
    canManageApplications,
    canManageTechnicalAccess,
    canReadTechnicalAccess,
    canEditApplication,
    applicationPermissions,
    canChangeConnectors,
    canChangeExternalIdentifier,
    detail,
    technicalDrafts,

    connectorMap,
    connectors,
    loadingConnectors,
    personMap,
    activeTab,
    setActiveTab,
    loadingDetail,
    detailAvailability,
    detailUnavailable,
    setAppDraft,
    buildAppDraft,
    deleteApplication,
    appDraft,
    saveApplication,
    savingApplication,
    draftPermissionDenied,
    applicationValidationErrors,
    clearApplicationSaveError,
    closeApplication,
    setApplicationEditing,
    openTechnicalAccess,
    technicalAccessDefinition,
    toggleRoleStatus,
    startDeleteRole,
    togglePermissionStatus,
    startDeletePermission,
  } = useBusinessApplications();

  const [connectorEditorDirty, setConnectorEditorDirty] = useState(false);
  const connectorEditorGuard = useRef<(() => Promise<boolean>) | null>(null);
  const connectorEditorDiscard = useRef<(() => void) | undefined>(undefined);
  const discardPending = useRef<Promise<boolean> | null>(null);
  const registerConnectorEditorGuard = useCallback((guard: (() => Promise<boolean>) | null, markDiscarded?: () => void) => {
    connectorEditorGuard.current = guard; connectorEditorDiscard.current = markDiscarded;
  }, []);
  const isCreating = Boolean(appDraft && !appDraft.id);
  const splitContext = useContext(SplitLayoutContext);
  const navigate = useNavigate();
  const isDirty = Boolean(appDraft && !isDeepEqual(appDraft, buildAppDraft(detail?.application)));
  const confirmDiscard = useCallback(async () => {
    if (savingApplication || technicalAccessDefinition || technicalDrafts.busy) return false;
    if (!isDirty && !connectorEditorDirty) return true;
    discardPending.current ??= confirmDiscardUnsavedChanges().finally(() => { discardPending.current = null; });
    const accepted = await discardPending.current;
    // El router no debe volver a preguntar por el hijo cuyo descarte ya autorizó el cierre del padre.
    if (accepted) connectorEditorDiscard.current?.();
    return accepted;
  }, [isDirty, connectorEditorDirty, savingApplication, technicalAccessDefinition, technicalDrafts.busy]);
  useEffect(() => {
    splitContext?.registerBeforeClose?.(confirmDiscard);
    return () => splitContext?.registerBeforeClose?.(null);
  }, [splitContext?.registerBeforeClose, confirmDiscard]);
  if (!detail && !isCreating) return null;
  const application = detail?.application ?? appDraft!;
  const draft = appDraft ?? buildAppDraft(application);
  const isEditing = Boolean(appDraft) && canManageApplications;
  const governedWorkActive = detailUnavailable || governedWorkActiveOf(application);
  const profileDisabled = !isEditing || savingApplication || governedWorkActive || (!isCreating && !applicationPermissions.update);
  const governedOperations = governedOperationsOf(application);
  const stateChangeTaskId = stateChangeTaskIdOf(application);
  const stateChangeNavigation = stateChangePendingOf(application) && stateChangeTaskId
    && !governedOperations?.some(operation => operation.taskId === stateChangeTaskId && hasVisibleGovernedOperation(operation))
    ? accessModelChangeTaskNavigation(stateChangeTaskId)
    : null;
  const fullHeightTab = ['procesos', 'conectores', 'technicalroles', 'permisos', 'cuentas', 'identidades'].includes(activeTab);
  const accessDetail = technicalDrafts.projected ?? detail;
  const roleMap = new Map((accessDetail?.technicalRoles ?? []).map(item => [String(item.id), item]));
  const permissionMap = new Map((accessDetail?.technicalPermissions ?? []).map(item => [String(item.id), item]));
  const changeEditing = (editing: boolean) => {
    if (savingApplication) return;
    clearApplicationSaveError();
    setApplicationEditing(
      editing,
      application.id ? String(application.id) : undefined,
    );
  };

  return (
    <EditableDetailPanel key={String(application.id ?? 'create')} item={application}
      isLoading={!isCreating && loadingDetail}
      loadingMessage="Cargando Aplicación..."
      isEditing={isEditing} onIsEditingChange={changeEditing} isSaving={savingApplication}
      canEdit={isCreating ? applicationPermissions.create : canEditApplication} editDisabled={governedWorkActive}
      canDelete={applicationPermissions.delete && !governedWorkActive}
      canSave={(isCreating ? applicationPermissions.create : canEditApplication) && !governedWorkActive} editTooltip="Editar"
      savePermissionDenied={draftPermissionDenied}
      onDelete={isCreating || !applicationPermissions.delete ? undefined : () => deleteApplication()} closeOnSave={false}
      saveLabel={isCreating ? 'Crear' : 'Guardar'}
      // La navegación confirma el descarte al cerrar el alta o volver a consulta.
      onSave={saveApplication} onCancel={isCreating ? closeApplication : undefined}
      noTopPadding fillAvailableHeight bodyClassName="min-h-0">
      {() => <div className="flex h-full min-h-0 flex-1 flex-col">
        <FullscreenFormHeader
          title={String(draft.name || 'Aplicación')}
          description="Responsables, procesos y conexiones de acceso de la Aplicación."
          icon={<AppWindow size={20} />}
        />
        <Tabs value={activeTab} resetOnOpen={false} onValueChange={async tab => { if (!connectorEditorGuard.current || await connectorEditorGuard.current()) setActiveTab(tab); }} ariaLabel="Secciones de la aplicación" scrollMask={!fullHeightTab}
          className="flex-1 min-h-0" contentClassName={fullHeightTab ? 'flex min-h-0 flex-1 flex-col overflow-hidden' : 'flex-1 min-h-0 overflow-y-auto'}
          tabClassName={fullHeightTab ? '!min-h-0 h-full overflow-hidden' : undefined}
          validationErrors={applicationValidationErrors}
          errorFieldsByTab={{ general: ['code', 'name'] }}>
          <Tab name="general" label="Datos generales" loading={loadingDetail && activeTab === 'general'}>
            <FormLayout>
              <ApplicationGeneralFields draft={draft} onChange={setAppDraft} disabled={profileDisabled} errors={applicationValidationErrors} />
              <OperationalAlerts
                governedOperations={governedOperations}
                pendingOperations={pendingOperationsOf(detail?.application)}
                beforeNavigate={confirmDiscard}
              />
              {stateChangeNavigation && <Link className="inline-block text-sm text-primary-color underline"
                {...stateChangeNavigation} onClick={async event => {
                  if (event.ctrlKey || event.metaKey || event.shiftKey || event.altKey || event.button !== 0) return;
                  event.preventDefault();
                  if (await confirmDiscard()) navigate(stateChangeNavigation.to, { state: stateChangeNavigation.state });
                }}>Ver tarea</Link>}
            </FormLayout>
          </Tab>
          <Tab name="responsables" label="Responsables" loading={loadingDetail && activeTab === 'responsables'}><ApplicationResponsibleFields draft={draft} onChange={setAppDraft} personMap={personMap} disabled={profileDisabled} /></Tab>
          <Tab name="procesos" label="Procesos de negocio"><BusinessProcessDualListSelector label="Procesos de negocio" subtitle="Procesos de negocio soportados o implementados por esta Aplicación." disabled={profileDisabled} selectedIds={draft.businessProcessIds} onSelectionChange={businessProcessIds => setAppDraft({ ...draft, businessProcessIds })} minHeight={0} maxHeight="h-full" /></Tab>
          <Tab name="conectores" label="Conectores" loading={(loadingDetail || loadingConnectors) && activeTab === 'conectores'}>
            <ApplicationConnectorsSelector subtitle="Conectores y plataformas técnicas que integran esta Aplicación." selectedIds={draft.connectorIds ?? (detail?.links ?? []).map(link => link.connectorId)}
              connectorLinks={detail?.links} connectors={connectors} loading={loadingDetail || loadingConnectors}
              saving={savingApplication} connectorMap={connectorMap}
              configurations={draft.connectorConfigurations} onEditorDirtyChange={setConnectorEditorDirty}
              registerEditorBeforeClose={registerConnectorEditorGuard}
              draftAccessConnectorIds={[...(draft.technicalRoles ?? []).map(item => item.model.connectorId), ...(draft.technicalPermissions ?? []).map(item => item.model.connectorId)].filter((id): id is string => Boolean(id))}
              onConfigurationChange={connectorConfigurations => setAppDraft({ ...draft, connectorConfigurations: connectorConfigurations.length ? connectorConfigurations : undefined })}
              readOnly={governedWorkActive || !isEditing || savingApplication || (!isCreating && !detailAvailability.connectors)}
              canChangeSelection={canChangeConnectors}
              canChangeIdentifier={canChangeExternalIdentifier}
              onSelectionChange={async connectorIds => {
                if (!isEditing || savingApplication || governedWorkActive || (!isCreating && !detailAvailability.connectors)) return;
                if (draft.connectorConfigurations?.some(item => !connectorIds.includes(item.connectorId))
                  && !await confirmDiscardUnsavedChanges()) return;
                const originalConnectorIds = draft.originalConnectorIds ?? (detail?.links ?? []).map(link => link.connectorId);
                const unchanged = !isCreating && isDeepEqual([...connectorIds].sort(), [...originalConnectorIds].sort());
                setAppDraft({
                  ...draft, connectorConfigurations: draft.connectorConfigurations?.some(item => connectorIds.includes(item.connectorId)) ? draft.connectorConfigurations.filter(item => connectorIds.includes(item.connectorId)) : undefined, connectorIds: unchanged ? undefined : connectorIds,
                  originalConnectorIds: isCreating || unchanged ? undefined : originalConnectorIds
                });
              }} />
          </Tab>
          <Tab name="technicalroles" label="Roles Técnicos" hidden={!canReadTechnicalAccess} loading={loadingDetail && activeTab === 'technicalroles'}>{accessDetail && <TechnicalRolesTab detail={accessDetail} technicalPermissionMap={permissionMap} technicalRoleMap={roleMap} connectorMap={connectorMap} readOnly={!canManageTechnicalAccess || governedWorkActive || !isEditing || savingApplication || technicalDrafts.busy || (!isCreating && !detailAvailability.accessModel)} onAdd={() => openTechnicalAccess('technicalroles')} onEdit={role => openTechnicalAccess('technicalroles', role)} onToggleStatus={role => void toggleRoleStatus(role)} onDelete={startDeleteRole} />}</Tab>
          <Tab name="permisos" label="Permisos técnicos" hidden={!canReadTechnicalAccess} loading={loadingDetail && activeTab === 'permisos'}>{accessDetail && <TechnicalPermissionsTab detail={accessDetail} connectorMap={connectorMap} readOnly={!canManageTechnicalAccess || governedWorkActive || !isEditing || savingApplication || technicalDrafts.busy || (!isCreating && !detailAvailability.accessModel)} onAdd={() => openTechnicalAccess('technicalpermissions')} onEdit={permission => openTechnicalAccess('technicalpermissions', permission)} onToggleStatus={permission => void togglePermissionStatus(permission)} onDelete={startDeletePermission} technicalRoleMap={roleMap} />}</Tab>
          <Tab name="cuentas" label="Cuentas" hidden={isCreating}>
            {application.id && <TechnicalRelationsTab parentId={String(application.id)} kind="application-accounts" />}
          </Tab>
          <Tab name="identidades" label="Identidades" hidden={isCreating}>
            {application.id && <TechnicalRelationsTab parentId={String(application.id)} kind="application-identities" />}
          </Tab>
        </Tabs>
      </div>}
    </EditableDetailPanel>
  );
}
