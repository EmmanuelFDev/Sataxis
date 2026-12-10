import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { useApplicationTechnicalDrafts } from './useApplicationTechnicalDrafts';
import { useQuery } from '@tanstack/react-query';
import { buildLookup, type AnyRecord } from '../../../utils/display';
import { getAccessApprovalPolicy } from '../../access-approval-policy/api/accessApprovalPolicyRepository';
import type { ActionExecutionMode } from '../../access-approval-policy/domain/accessApprovalPolicyTypes';
import { useApplicationCatalog } from './useApplicationCatalog';
import { useApplicationCrud } from './useApplicationCrud';
import { useApplicationDetail } from './useApplicationDetail';
import { useApplicationTechnicalPermissions } from './useApplicationTechnicalPermissions';
import { useApplicationTechnicalRoles } from './useApplicationTechnicalRoles';
import { useConnectorCatalog } from './useConnectorCatalog';
import { governedWorkActiveOf, type ActiveTab, type ConfirmState } from '../domain/businessApplicationModel';
import { useToastNotification } from '@/shared/hooks/useToastNotification';
import { useUnsavedChangesBeforeUnload } from '@/shared/hooks/useUnsavedChangesBeforeUnload';
import { isDeepEqual } from '@/shared/utils/isDeepEqual';
import { useBusinessProcessOptionsQuery } from '@/features/business-processes';
import { applyGovernedEntityStates } from '@/shared/governed-operations/governedEntityState';
import { useGovernedTerminalTransition } from '@/shared/governed-operations/useGovernedTerminalTransition';
import {
  useBusinessApplicationGovernedDetailState,
  useBusinessApplicationGovernedStates,
} from './useBusinessApplicationGovernedState';
import type { BusinessApplicationGovernedScope } from '../api/businessApplicationGovernedState';
import { confirmDiscardUnsavedChanges } from '@/shared/forms/confirmDiscardUnsavedChanges';
import { useBusinessApplicationNavigation } from './useBusinessApplicationNavigation';
import { useAuth } from '@/features/auth/AuthContext';
import { useCatalogPermissions } from '@/features/auth/useCatalogPermissions';
import { useResourcePermission } from '@/features/auth/AuthContext';
import { useActionExecutionPolicy } from '@/features/access-approval-policy/hooks/useActionExecutionPolicy';

export function useBusinessApplicationsController(initialTab: ActiveTab = 'general', initialPageSize = 10) {
  const { loading: loadingAuth, sessionExpired } = useAuth();
  const permissions = useCatalogPermissions('BusinessApplication');
  const canChangeConnectors = useResourcePermission('BusinessApplication.UpdateConnectors');
  const canChangeExternalIdentifier = useResourcePermission('BusinessApplication.UpdateExternalIdentifier');
  const rolePermissions = useCatalogPermissions('TechnicalRole');
  const technicalPermissionPermissions = useCatalogPermissions('TechnicalPermission');
  const canComposeRole = useResourcePermission('TechnicalRole.ChangeTechnicalComposition');
  const canReadTechnicalAccess = rolePermissions.read && technicalPermissionPermissions.read;
  const canManageTechnicalAccess = permissions.read && canReadTechnicalAccess && (canComposeRole
    || [rolePermissions, technicalPermissionPermissions].some(grants => grants.create || grants.update || grants.delete || grants.activate || grants.deactivate));
  const canEditApplication = permissions.update || canChangeConnectors || canChangeExternalIdentifier || canManageTechnicalAccess;
  const canManageApplications = !loadingAuth && !sessionExpired && (permissions.create || canEditApplication);
  const canReadChangeGovernance = useResourcePermission('ActionGovernancePolicy.Read');
  const canManageRef = useRef({ create: permissions.create, edit: canEditApplication });
  canManageRef.current = { create: permissions.create, edit: canEditApplication };
  const applicationKey = useRef(crypto.randomUUID());
  const { notifyError } = useToastNotification();
  const navigationGuardRef = useRef<() => Promise<boolean>>(async () => true);
  const navigationRevisionRef = useRef(0);
  const applicationNavigation = useBusinessApplicationNavigation({
    canChangeSelection: () => navigationGuardRef.current(),
  });
  const [technicalAccessDefinition, setTechnicalAccessDefinition] = useState<{
    kind: 'technicalroles' | 'technicalpermissions'; id?: string;
  } | null>(null);
  const [error, setErrorState] = useState('');
  const setError = useCallback((message: string) => {
    setErrorState(message);
    if (message) notifyError(message);
  }, [notifyError]);
  const [notice, setNotice] = useState('');
  const [confirm, setConfirm] = useState<ConfirmState | null>(null);
  const applicationDeletePolicy = useActionExecutionPolicy({ entityType: 'BusinessApplication', operationType: 'Delete' });
  const actionPolicyQuery = useQuery({ queryKey: ['action-governance-settings'],
    queryFn: ({ signal }) => getAccessApprovalPolicy(signal), staleTime: 60_000, enabled: canReadChangeGovernance });
  const roleDeletePolicy = useActionExecutionPolicy({ entityType: 'TechnicalRole', operationType: 'Delete' });
  const permissionDeletePolicy = useActionExecutionPolicy({ entityType: 'TechnicalPermission', operationType: 'Delete' });
  const deleteMode = (entityType: string): ActionExecutionMode => entityType === 'BusinessApplication'
    ? applicationDeletePolicy.mode ?? 'Governed' : entityType === 'TechnicalRole' ? roleDeletePolicy.mode ?? 'Governed'
    : entityType === 'TechnicalPermission' ? permissionDeletePolicy.mode ?? 'Governed' : actionPolicyQuery.data?.actionPolicies?.find(
    item => item.entityType === entityType && item.operationType === 'Delete',
  )?.mode ?? 'Governed';
  const governedStatesQuery = useBusinessApplicationGovernedStates();

  const {
    applications,

    search,
    setSearch,
    statusFilter,
    setStatusFilter,
    businessProcessId,
    setBusinessProcessId,
    page,
    setPage,
    pageSize,
    setPageSize,
    total,
    loadingList,
    refreshingList,
    filteredApplications,
    sort,
    changeSort,
    loadList,
    reportContext,
  } = useApplicationCatalog({
    setError,
    initialPageSize,
  });
  const businessProcessOptions = useBusinessProcessOptionsQuery();

  const {
    connectors,
    loadingConnectors,
    ensureConnectors,
  } = useConnectorCatalog({ setError });

  const {
    detail,
    setDetail,
    activeTab,
    setActiveTab,
    loadingDetail,
    detailAvailability,
    detailUnavailable,
    openDetail,
    openDetailById,
    reloadDetail,
  } = useApplicationDetail({
    canReadTechnicalAccess,
    initialTab,
    setError,
    ensureConnectors,
  });

  const governedDetailScope: BusinessApplicationGovernedScope | null = activeTab === 'conectores'
    ? 'connectors'
    : activeTab === 'technicalroles' || activeTab === 'permisos'
      ? 'accessmodel'
      : null;
  const governedDetailQuery = useBusinessApplicationGovernedDetailState(
    String(detail?.application?.id ?? ''),
    governedDetailScope,
  );
  useEffect(() => {
    const error = governedStatesQuery.error || governedDetailQuery.error || actionPolicyQuery.error;
    if (error) notifyError(error);
  }, [governedStatesQuery.error, governedDetailQuery.error, actionPolicyQuery.error, notifyError]);
  const governedApplications = useMemo(
    () => applyGovernedEntityStates(applications, governedStatesQuery.data),
    [applications, governedStatesQuery.data],
  );

  useEffect(() => {
    if (!governedStatesQuery.data) return;
    setDetail(current => {
      if (!current) return current;
      const [application] = applyGovernedEntityStates(
        [current.application],
        governedStatesQuery.data,
      );
      return application ? { ...current, application } : { ...current, application: { ...current.application, isDeleted: true } };
    });
  }, [governedStatesQuery.data, detail?.application?.id, setDetail]);

  useEffect(() => {
    const state = governedDetailQuery.data;
    if (!state) return;
    setDetail(current => {
      if (!current || String(current.application.id ?? '') !== state.businessApplicationId) {
        return current;
      }
      return {
        ...current,
        links: governedDetailScope === 'connectors'
          ? applyGovernedEntityStates(current.links, state.connectorLinks)
          : current.links,
        technicalRoles: governedDetailScope === 'accessmodel'
          ? applyGovernedEntityStates(current.technicalRoles, state.technicalRoles)
          : current.technicalRoles,
        technicalPermissions: governedDetailScope === 'accessmodel'
          ? applyGovernedEntityStates(current.technicalPermissions, state.technicalPermissions)
          : current.technicalPermissions,
      };
    });
  }, [governedDetailQuery.data, governedDetailScope, setDetail]);

  const refreshDetailAtTerminal = useCallback(async () => {
    if (detail) await reloadDetail(activeTab);
  }, [activeTab, detail, reloadDetail]);
  const detailOperations = useMemo(() => governedDetailQuery.data
    ? [
      ...governedDetailQuery.data.connectorLinks,
      ...governedDetailQuery.data.technicalRoles,
      ...governedDetailQuery.data.technicalPermissions,
    ].flatMap(state => state.governedOperations)
    : [], [governedDetailQuery.data]);
  useGovernedTerminalTransition(detailOperations, refreshDetailAtTerminal);

  const connectorMap = useMemo(() => buildLookup(connectors), [connectors]);
  const personMap = useMemo(() => buildLookup(detail?.persons ?? []), [detail?.persons]);
  const technicalRoleMap = useMemo(() => buildLookup(detail?.technicalRoles ?? []), [detail?.technicalRoles]);
  const technicalPermissionMap = useMemo(() => buildLookup(detail?.technicalPermissions ?? []), [detail?.technicalPermissions]);
  const businessProcessMap = useMemo(
    () => new Map(businessProcessOptions.items.map(item => [String(item.id), item])),
    [businessProcessOptions.items],
  );

  const {
    appDraft,
    setAppDraft,
    buildAppDraft,
    saveApplication,
    savingApplication,
    draftPermissionDenied,
    applicationSaveError,
    applicationValidationErrors,
    clearApplicationSaveError,
    acceptApplicationRelationReload,
    deleteApplication,
    toggleApplicationStatus,
    statusChangingId,
  } = useApplicationCrud({
    detail,
    detailUnavailable,

    deleteMode: deleteMode('BusinessApplication'),
    connectorDeleteMode: deleteMode('BusinessApplicationConnector'),
    connectorMap,
    setDetail,
    setNotice,
    setConfirm,
    loadList,
    onSaved: () => { void applicationNavigation.clearSelection(true); },
    onDeleted: () => { void applicationNavigation.clearSelection(true); },
  });

  const technicalDrafts = useApplicationTechnicalDrafts(appDraft, setAppDraft, detail, connectors, applicationKey.current);
  const applicationDraftDirty = Boolean(
    appDraft && !isDeepEqual(appDraft, buildAppDraft(detail?.application)),
  );
  const confirmApplicationNavigation = useCallback(async () => {
    if (savingApplication || technicalAccessDefinition || technicalDrafts.busy) return false;
    if (!applicationDraftDirty) return true;
    return confirmDiscardUnsavedChanges();
  }, [applicationDraftDirty, savingApplication, technicalAccessDefinition, technicalDrafts.busy]);
  navigationGuardRef.current = confirmApplicationNavigation;
  // El borrador de Aplicación sigue protegido mientras se muestra el editor de un acceso técnico.
  useUnsavedChangesBeforeUnload(applicationDraftDirty, savingApplication);

  const navigationId = applicationNavigation.navigation.id;
  const navigationMode = applicationNavigation.navigation.mode;
  const navigationModeRef = useRef(navigationMode);
  navigationModeRef.current = navigationMode;
  const isCreateNavigation = navigationMode === 'create' && (permissions.create || Boolean(appDraft));

  // La selección determina qué agregado se hidrata. Alternar consulta/edición sólo
  // crea o descarta un borrador local y nunca vuelve a consultar el backend.
  useEffect(() => {
    const revision = ++navigationRevisionRef.current;
    let active = true;
    setTechnicalAccessDefinition(null);
    clearApplicationSaveError();

    if (!isCreateNavigation && !navigationId) {
      setAppDraft(null);
      setDetail(null);
      setActiveTab(initialTab);
      return () => { active = false; };
    }
    if (isCreateNavigation) {
      setDetail(null);
      setActiveTab(initialTab);
      setAppDraft(canManageRef.current.create ? buildAppDraft() : null);
      return () => { active = false; };
    }
    if (!navigationId) {
      setAppDraft(null);
      setDetail(null);
      return () => { active = false; };
    }

    setAppDraft(null);
    const targetTab = detail ? activeTab : initialTab;
    void openDetailById(String(navigationId), targetTab).then(application => {
      if (!active || revision !== navigationRevisionRef.current) return;
      setAppDraft(
        canManageRef.current.edit && navigationModeRef.current === 'edit' && application
          ? buildAppDraft(application)
          : null,
      );
    });
    return () => { active = false; };
  }, [navigationId, isCreateNavigation]);

  useEffect(() => {
    if (isCreateNavigation || !navigationMode || !navigationId) return;
    // Cerrar el editor técnico sólo cuando cambia la navegación. Un refresco
    // de la misma Aplicación debe conservar el formulario y su borrador.
    setTechnicalAccessDefinition(null);
    clearApplicationSaveError();
  }, [navigationId, navigationMode, isCreateNavigation]);

  useEffect(() => {
    if (isCreateNavigation || !navigationMode || !navigationId) return;
    if (navigationMode === 'view') {
      setAppDraft(null);
      return;
    }

    const application = detail?.application;
    if (!application || String(application.id) !== String(navigationId)) return;
    // openDetailById monta primero una identidad provisional. Código y nombre son
    // obligatorios en el contrato y acreditan que la ficha ya fue hidratada.
    if (!application.code && !application.name) return;
    setAppDraft(current => current ?? (canEditApplication ? buildAppDraft(application) : null));
  }, [navigationId, navigationMode, isCreateNavigation, detail?.application, canEditApplication]);

  const openApplication = useCallback(async (
    application: AnyRecord,
    mode: 'view' | 'edit' = 'view',
  ) => {
    if (savingApplication || loadingDetail || (mode === 'edit' && !canEditApplication)) return false;
    const applicationId = application.id ? String(application.id) : '';
    if (!applicationId) return false;
    applicationNavigation.selectApplication(applicationId, mode);
    return true;
  }, [applicationNavigation, loadingDetail, savingApplication, canEditApplication]);

  const createApplication = useCallback(async () => {
    if (!permissions.create || savingApplication || loadingDetail) return false;
    applicationNavigation.createApplication();
    return true;
  }, [applicationNavigation, loadingDetail, savingApplication, permissions.create]);

  const closeApplication = useCallback((force = false) => {
    if (savingApplication) return Promise.resolve(false);
    // SplitLayout ya consultó beforeClose antes de pedir un cierre forzado.
    return applicationNavigation.clearSelection(force);
  }, [applicationNavigation, savingApplication]);

  const setApplicationEditing = useCallback((
    editing: boolean,
    applicationId?: string,
  ) => {
    if (savingApplication || (editing && !canEditApplication)) return;
    const targetId = applicationId
      || (detail?.application.id ? String(detail.application.id) : '');
    if (!targetId) return;
    applicationNavigation.setEditing(editing, targetId);
  }, [applicationNavigation, detail?.application.id, savingApplication, canEditApplication]);

  function openTechnicalAccess(kind: 'technicalroles' | 'technicalpermissions', item?: AnyRecord) {
    if (!canManageTechnicalAccess || !appDraft || savingApplication || technicalDrafts.busy) return;
    const grants = kind === 'technicalroles' ? rolePermissions : technicalPermissionPermissions;
    if (item ? !(grants.update || kind === 'technicalroles' && canComposeRole) : !grants.create) return;
    if (detailUnavailable || governedWorkActiveOf(detail?.application) || governedWorkActiveOf(item)) {
      notifyError('La Aplicación o el acceso técnico tiene un cambio gobernado en curso.');
      return;
    }
    setTechnicalAccessDefinition({ kind, id: item?.id ? String(item.id) : undefined });
  }
  useEffect(() => {
    if (appDraft && ['conectores', 'technicalroles', 'permisos'].includes(activeTab)) void ensureConnectors();
  }, [activeTab, ensureConnectors]);

  const {
    technicalRoleDraft,
    technicalRolePreview,
    setRoleDraft,
    technicalRoleDraftFrom,
    openTechnicalRole,
    previewRole,
    saveRole,
    toggleRoleStatus,
    startDeleteRole,
  } = useApplicationTechnicalRoles({
    detail,
    connectorMap,
    deleteMode: deleteMode('TechnicalRole'),
    setNotice,
    setConfirm,
    reloadDetail: tab => reloadDetail(tab, acceptApplicationRelationReload),
  });

  const {
    technicalPermissionDraft,
    setPermissionDraft,
    technicalPermissionDraftFrom,
    openTechnicalPermission,
    savePermission,
    togglePermissionStatus,
    startDeletePermission,
  } = useApplicationTechnicalPermissions({
    detail,
    connectors,
    connectorMap,
    deleteMode: deleteMode('TechnicalPermission'),
    setNotice,
    setConfirm,
    reloadDetail: tab => reloadDetail(tab, acceptApplicationRelationReload),
  });

  return {
    canManageApplications,
    canManageTechnicalAccess,
    canReadTechnicalAccess,
    canEditApplication,
    applicationPermissions: permissions,
    canChangeConnectors,
    canChangeExternalIdentifier,
    technicalDrafts,
    technicalAccessDefinition,
    closeTechnicalAccess: () => setTechnicalAccessDefinition(null),
    openTechnicalAccess,
    reloadAfterTechnicalAccessSave: () => reloadDetail(activeTab, acceptApplicationRelationReload),
    applications: governedApplications,

    connectors,
    loadingConnectors,
    search,
    setSearch,
    openApplication,
    createApplication,
    closeApplication,
    setApplicationEditing,
    detail,
    setDetail,
    activeTab,
    setActiveTab,
    loadingList,
    refreshingList,
    loadingDetail,
    detailAvailability,
    detailUnavailable,
    error: error
      || (governedStatesQuery.error instanceof Error ? governedStatesQuery.error.message : '')
      || (governedDetailQuery.error instanceof Error ? governedDetailQuery.error.message : ''),
    notice,
    appDraft,
    setAppDraft,
    technicalRoleDraft,
    technicalRolePreview,
    setRoleDraft,
    technicalPermissionDraft,
    setPermissionDraft,
    confirm,
    setConfirm,
    businessProcesses: businessProcessOptions.items,
    businessProcessMap,
    connectorMap,
    personMap,
    technicalRoleMap,
    technicalPermissionMap,
    filteredApplications: applyGovernedEntityStates(filteredApplications, governedStatesQuery.data),
    sort,
    changeSort,
    statusFilter,
    setStatusFilter,
    businessProcessId,
    setBusinessProcessId,
    page,
    setPage,
    pageSize,
    setPageSize,
    total,
    loadList,
    reportContext,
    openDetail,
    reloadDetail,
    buildAppDraft,
    saveApplication: () => !(isCreateNavigation ? permissions.create : canEditApplication)
      || technicalDrafts.busy || technicalAccessDefinition ? Promise.resolve(false) : saveApplication(),
    savingApplication: savingApplication || technicalDrafts.busy,
    draftPermissionDenied,
    applicationSaveError,
    applicationValidationErrors,
    clearApplicationSaveError,
    deleteApplication: (...args: Parameters<typeof deleteApplication>) => { if (permissions.delete) return deleteApplication(...args); },
    toggleApplicationStatus: (...args: Parameters<typeof toggleApplicationStatus>) => {
      if (permissions.activate || permissions.deactivate) return toggleApplicationStatus(...args);
    },
    statusChangingId,
    technicalRoleDraftFrom,
    openTechnicalRole,
    previewRole,
    saveRole: (...args: Parameters<typeof saveRole>) => { if (canManageTechnicalAccess) return saveRole(...args); },
    toggleRoleStatus: (item: Parameters<typeof toggleRoleStatus>[0]) => { if (canManageTechnicalAccess && (item.status === 'Active' ? rolePermissions.deactivate : rolePermissions.activate)) return appDraft ? technicalDrafts.toggle('technicalroles', item) : toggleRoleStatus(item); },
    startDeleteRole: (item: Parameters<typeof startDeleteRole>[0]) => { if (canManageTechnicalAccess && rolePermissions.delete) return appDraft ? void technicalDrafts.remove('technicalroles', item) : startDeleteRole(item); },
    technicalPermissionDraftFrom,
    openTechnicalPermission,
    savePermission: (...args: Parameters<typeof savePermission>) => { if (canManageTechnicalAccess) return savePermission(...args); },
    togglePermissionStatus: (item: Parameters<typeof togglePermissionStatus>[0]) => { if (canManageTechnicalAccess && (item.status === 'Active' ? technicalPermissionPermissions.deactivate : technicalPermissionPermissions.activate)) return appDraft ? technicalDrafts.toggle('technicalpermissions', item) : togglePermissionStatus(item); },
    startDeletePermission: (item: Parameters<typeof startDeletePermission>[0]) => { if (canManageTechnicalAccess && technicalPermissionPermissions.delete) return appDraft ? void technicalDrafts.remove('technicalpermissions', item) : startDeletePermission(item); },
  };
}

export type BusinessApplicationsController = ReturnType<typeof useBusinessApplicationsController>;
