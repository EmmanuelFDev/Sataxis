import { createContext, useCallback, useContext, useEffect, useMemo, useRef, useState } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import { api, clearToken, CurrentSysUser, getToken, onUnauthorized, setToken } from '../../services/api';
import { UnsavedChangesNavigationContext } from '@/shared/hooks/UnsavedChangesNavigationContext';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';

type AuthContextValue = {
  currentSysUser: CurrentSysUser | null;
  loading: boolean;
  loginEventId: string | null;
  sessionExpired: boolean;
  login: (email: string, password: string) => Promise<void>;
  logout: () => void;
  refreshResourcePermissions: () => Promise<CurrentSysUser | undefined>;
};

const AuthContext = createContext<AuthContextValue | undefined>(undefined);
const protectedCatalogQueries = [
  ['ReportCenter.Read', ['report-access']],
  ['ReportCenter.Read', DOMAIN_QUERIES.reportDefinitions.keys.domain],
  ['ReportDefinition.Read', DOMAIN_QUERIES.reportDefinitions.keys.domain],
  ['ReportRun.Read', DOMAIN_QUERIES.reportRuns.keys.domain],
  ['ReportRun.Download', DOMAIN_QUERIES.reportRuns.keys.domain],
  ['SoDRule.Read', DOMAIN_QUERIES.sodRules.keys.domain],
  ['SysUser.Read', DOMAIN_QUERIES.sysUsers.keys.domain],
  ['SysRole.Read', DOMAIN_QUERIES.sysRoles.keys.domain],
  ['SysGroup.Read', DOMAIN_QUERIES.sysGroups.keys.domain],
  ['AuditLog.Read', DOMAIN_QUERIES.auditLogs.keys.domain],
  ['AuditLog.ReadDetails', DOMAIN_QUERIES.auditLogs.keys.domain],
  ['AuditLog.ReadTechnical', DOMAIN_QUERIES.auditLogs.keys.domain],
  ['Configuration.Read', ['enterprise-configuration']],
  ['SecurityMatrix.Read', ['security-matrices']],
  ['SecurityMatrix.Read', ['security-matrix-versions']],
  ['Dashboard.ReadExecutive', DOMAIN_QUERIES.dashboard.keys.domain],
  ['SecurityMatrix.Read', DOMAIN_QUERIES.dashboard.keys.domain],
  ['AuditLog.Read', DOMAIN_QUERIES.reportDefinitions.keys.domain],
  ['AuditLog.ReadDetails', DOMAIN_QUERIES.reportDefinitions.keys.domain],
  ['SoDViolation.Read', DOMAIN_QUERIES.reportDefinitions.keys.domain],
  ['Position.Read', DOMAIN_QUERIES.positions.keys.domain],
  ['OrganizationUnitType.Read', DOMAIN_QUERIES.organizationUnitTypes.keys.domain],
  ['Company.Read', DOMAIN_QUERIES.companies.keys.domain],
  ['BusinessProcess.Read', DOMAIN_QUERIES.businessProcesses.keys.domain],
  ['CostCenter.Read', DOMAIN_QUERIES.costCenters.keys.domain],
  ['OrganizationUnit.Read', DOMAIN_QUERIES.organizationUnits.keys.domain],
  ['OrganizationUnit.Read', DOMAIN_QUERIES.organizationTree.keys.domain],
  ['LaborRole.Read', DOMAIN_QUERIES.laborRoles.keys.domain],
  ['Person.Read', DOMAIN_QUERIES.persons.keys.domain],
  ['AgileTribe.Read', DOMAIN_QUERIES.agileTribes.keys.domain],
  ['AgileSquad.Read', DOMAIN_QUERIES.agileSquads.keys.domain],
  ['AgileChapter.Read', DOMAIN_QUERIES.agileChapters.keys.domain],
  ['AgileGuild.Read', DOMAIN_QUERIES.agileGuilds.keys.domain],
  ['AgileTribe.Read', DOMAIN_QUERIES.agileStructures.keys.domain],
  ['AgileSquad.Read', DOMAIN_QUERIES.agileStructures.keys.domain],
  ['AgileChapter.Read', DOMAIN_QUERIES.agileStructures.keys.domain],
  ['AgileGuild.Read', DOMAIN_QUERIES.agileStructures.keys.domain],
  ['AgileRole.Read', DOMAIN_QUERIES.agileRoles.keys.domain],
  ['AgileRole.Read', DOMAIN_QUERIES.agileRoleConfigurations.keys.domain],
  ['Account.Read', DOMAIN_QUERIES.accounts.keys.domain],
  ['Account.Read', DOMAIN_QUERIES.accountDiscoveryExecutions.keys.domain],
  ['Person.Read', DOMAIN_QUERIES.accountDiscoveryExecutions.keys.domain],
  ['Connector.Read', DOMAIN_QUERIES.accountDiscoveryExecutions.keys.domain],
  ['Account.ReadDiscovery', DOMAIN_QUERIES.accountDiscoveryExecutions.keys.domain],
  ['Account.PreviewDiscovery', DOMAIN_QUERIES.accountDiscoveryExecutions.keys.domain],
  ['Connector.PreviewData', DOMAIN_QUERIES.accountDiscoveryExecutions.keys.domain],
  ['Account.Read', DOMAIN_QUERIES.accountDiscoveryObservations.keys.domain],
  ['Person.Read', DOMAIN_QUERIES.accountDiscoveryObservations.keys.domain],
  ['Connector.Read', DOMAIN_QUERIES.accountDiscoveryObservations.keys.domain],
  ['Account.ReadDiscovery', DOMAIN_QUERIES.accountDiscoveryObservations.keys.domain],
  ['Account.ReadRecipients', DOMAIN_QUERIES.persons.keys.domain],
  ['BusinessApplication.Read', DOMAIN_QUERIES.businessApplications.keys.domain],
  ['Connector.Read', DOMAIN_QUERIES.connectors.keys.domain],
  ['Connector.Read', DOMAIN_QUERIES.accountPolicies.keys.domain],
  ['Connector.Create', DOMAIN_QUERIES.accountPolicies.keys.domain],
  ['Connector.UpdateAttributes', DOMAIN_QUERIES.accountPolicies.keys.domain],
  ['TechnicalConnection.Read', DOMAIN_QUERIES.technicalConnections.keys.domain],
  ['TechnicalPlatform.Read', DOMAIN_QUERIES.technicalPlatforms.keys.domain],
  ['TechnicalRole.Read', DOMAIN_QUERIES.technicalRoles.keys.domain],
  ['TechnicalPermission.Read', DOMAIN_QUERIES.technicalPermissions.keys.domain],
  ['ActionGovernancePolicy.Read', DOMAIN_QUERIES.actionGovernancePolicies.keys.domain],
  ['AccessGovernancePolicy.Read', DOMAIN_QUERIES.accessGovernancePolicies.keys.domain],
  ['ChangeTask.Read', DOMAIN_QUERIES.accessChangeTasks.keys.domain],
  ['ChangeTask.Dispatch', DOMAIN_QUERIES.accessChangeTasks.keys.domain],
  ['ChangeTask.RetryDispatch', DOMAIN_QUERIES.accessChangeTasks.keys.domain],
  ['ChangeTask.Withdraw', DOMAIN_QUERIES.accessChangeTasks.keys.domain],
  ['CertificationCampaign.Read', DOMAIN_QUERIES.certificationCampaigns.keys.domain],
  ['CertificationCampaignRun.Read', DOMAIN_QUERIES.certificationCampaignRuns.keys.domain],
  ['ScheduledJob.Read', DOMAIN_QUERIES.scheduledJobs.keys.domain],
  ['Worker.Read', DOMAIN_QUERIES.executionQueue.keys.domain],
  ['Worker.ReadLogs', DOMAIN_QUERIES.executionQueue.keys.domain],
  ['AccessDeviation.Read', DOMAIN_QUERIES.accessDeviations.keys.domain],
  ['AccessPolicyException.Read', DOMAIN_QUERIES.accessPolicyExceptions.keys.domain],
  ['ChangeTask.Read', DOMAIN_QUERIES.accessRemediationTasks.keys.domain],
] as const;

export function AuthProvider({ children }: { children: React.ReactNode }) {
  const [currentSysUser, setCurrentSysUser] = useState<CurrentSysUser | null>(null);
  const [loading, setLoading] = useState(Boolean(getToken()));
  const [loginEventId, setLoginEventId] = useState<string | null>(null);
  const [sessionExpired, setSessionExpired] = useState(false);
  const user = useRef(currentSysUser);
  const permissionRefresh = useRef<() => Promise<CurrentSysUser | undefined>>(async () => undefined);
  const refreshResourcePermissions = useCallback(() => permissionRefresh.current(), []);
  const loginAttempt = useRef(0);
  const signingOut = useRef(false);
  const navigation = useContext(UnsavedChangesNavigationContext);
  const queryClient = useQueryClient();

  useEffect(() => {
    const controller = new AbortController();
    const unsubscribe = onUnauthorized(() => {
      setLoginEventId(null);
      setSessionExpired(Boolean(user.current));
    });
    let generation = 0;
    const refreshPermissions = async () => {
      const token = getToken();
      if (!token || !user.current) return;
      const request = ++generation;
      return api.me(controller.signal).then(value => {
        if (controller.signal.aborted || request !== generation || getToken() !== token || user.current?.id !== value.id) return;
        const lostRead = protectedCatalogQueries.filter(([permission]) => user.current?.resourcePermissionKeys?.includes(permission)
          && !value.resourcePermissionKeys?.includes(permission));
        user.current = value;
        setCurrentSysUser(value);
        for (const [permission, queryKey] of lostRead) {
          const filters = { queryKey };
          void queryClient.cancelQueries(filters).then(() => {
            if (!user.current?.resourcePermissionKeys?.includes(permission)) queryClient.removeQueries(filters);
          });
        }
        return value;
      }).catch(() => undefined);
    };
    permissionRefresh.current = refreshPermissions;
    window.addEventListener('focus', refreshPermissions);
    window.addEventListener('online', refreshPermissions);
    window.addEventListener('auth:permissions-denied', refreshPermissions);

    const initialToken = getToken();
    if (initialToken) {
      api.me(controller.signal)
        .then(value => {
          if (controller.signal.aborted || getToken() !== initialToken) return;
          user.current = value;
          setCurrentSysUser(value);
        })
        .catch(() => { if (!controller.signal.aborted && getToken() === initialToken) clearToken(); })
        .finally(() => { if (!controller.signal.aborted) setLoading(false); });
    }

    return () => {
      controller.abort();
      permissionRefresh.current = async () => undefined;
      unsubscribe();
      window.removeEventListener('focus', refreshPermissions);
      window.removeEventListener('online', refreshPermissions);
      window.removeEventListener('auth:permissions-denied', refreshPermissions);
    };
  }, [queryClient]);

  const value = useMemo<AuthContextValue>(() => ({
    refreshResourcePermissions,
    currentSysUser,
    loading,
    loginEventId,
    sessionExpired,
    login: async (email: string, password: string) => {
      const attempt = ++loginAttempt.current;
      const recoveringUser = sessionExpired ? user.current : null;
      const response = await api.login(email, password);
      if (attempt !== loginAttempt.current) throw new Error('El ingreso fue cancelado. Volvé a iniciar sesión.');
      if (recoveringUser && response.sysUser.id !== recoveringUser.id)
        throw new Error('Para recuperar el borrador, ingresá con el mismo usuario. Para usar otra cuenta, cerrá la sesión.');
      if (recoveringUser && [...new Set(recoveringUser.roles)].sort().join('\n') !== [...new Set(response.sysUser.roles)].sort().join('\n'))
        throw new Error('Tus permisos cambiaron. Cerrá la sesión antes de volver a ingresar; se pedirá confirmar el descarte del borrador.');
      if (recoveringUser
        && [...(recoveringUser.resourcePermissionKeys ?? [])].sort().join('\n') !== [...(response.sysUser.resourcePermissionKeys ?? [])].sort().join('\n'))
        throw new Error('Tus permisos cambiaron. Cerrá la sesión antes de volver a ingresar; se pedirá confirmar el descarte del borrador.');
      setToken(response.accessToken);
      setLoginEventId(crypto.randomUUID());
      user.current = response.sysUser;
      setCurrentSysUser(response.sysUser);
      setSessionExpired(false);
    },
    logout: () => {
      if (signingOut.current) return;
      signingOut.current = true;
      void (async () => {
        try {
          if (navigation?.confirmDeparture && !await navigation.confirmDeparture()) return;
          ++loginAttempt.current;
          clearToken();
          queryClient.clear();
          user.current = null;
          setLoginEventId(null);
          setCurrentSysUser(null);
          setSessionExpired(false);
        } finally { signingOut.current = false; }
      })();
    }
  }), [currentSysUser, loading, loginEventId, sessionExpired, navigation, queryClient, refreshResourcePermissions]);

  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>;
}

export function useAuth() {
  const context = useContext(AuthContext);
  if (!context) throw new Error('useAuth debe usarse dentro de AuthProvider');
  return context;
}

export function useResourcePermission(key: string) {
  return useGrantedResourcePermissions()?.includes(key) === true;
}

export function useGrantedResourcePermissions() {
  return useContext(AuthContext)?.currentSysUser?.resourcePermissionKeys;
}

export function useRefreshResourcePermissionsWhileEditing(isEditing: boolean) {
  const refresh = useContext(AuthContext)?.refreshResourcePermissions;
  useEffect(() => {
    if (!isEditing || !refresh) return;
    const interval = window.setInterval(() => { void refresh(); }, 5000);
    return () => window.clearInterval(interval);
  }, [isEditing, refresh]);
  return refresh;
}
