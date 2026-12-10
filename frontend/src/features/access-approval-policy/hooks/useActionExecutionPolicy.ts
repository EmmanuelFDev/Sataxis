import { useMemo } from 'react';
import { useQuery } from '@tanstack/react-query';
import { getAccessApprovalPolicy } from '../api/accessApprovalPolicyRepository';
import type { ActionExecutionMode, ActionExecutionPolicy, OperationReasonMode } from '../domain/accessApprovalPolicyTypes';
import { queryErrorNotification } from '@/shared/query/queryErrorNotification';
import { useResourcePermission } from '@/features/auth/AuthContext';
import { api } from '@/services/api';

export interface UseActionExecutionPolicyOptions {
  entityType: string;
  operationType: string;
  enabled?: boolean;
}

export interface ActionExecutionPolicyResolution {
  mode: ActionExecutionMode | undefined;
  requiredApprovalCount: number | undefined;
  operationReasonMode: OperationReasonMode | undefined;
  operationReasonRequiredByApproval: boolean | undefined;
  isLoading: boolean;
  isReady: boolean;
  error: Error | null;
}

export const actionExecutionPoliciesQueryKey = ['access-change-approval-policy'] as const;
type OperationPolicy = Pick<ActionExecutionPolicy, 'entityType' | 'operationType' | 'mode'
  | 'requiredApprovalCount' | 'operationReasonMode' | 'operationReasonRequiredByApproval'>;

/** Resuelve una política efectiva sin exponer la consulta agregada a los consumidores. */
export function useActionExecutionPolicy({
  entityType,
  operationType,
  enabled = true,
}: UseActionExecutionPolicyOptions): ActionExecutionPolicyResolution {
  const formalAssignmentCancellation = entityType === 'PersonOrganizationalAssignment' && operationType === 'Delete';
  const scoped = formalAssignmentCancellation || ['Position', 'OrganizationUnitType', 'Company', 'BusinessProcess',
    'CostCenter', 'OrganizationUnit', 'LaborRole', 'Person', 'AgileTribe', 'AgileSquad', 'AgileChapter',
    'AgileGuild', 'AgileRole', 'Account', 'BusinessApplication', 'Connector', 'TechnicalConnection',
    'TechnicalPlatform', 'TechnicalRole', 'TechnicalPermission', 'AccessGovernancePolicy', 'AccessPolicyException',
    'CertificationCampaign', 'ScheduledJob', 'SoDRule', 'SysGroup', 'SysRole', 'SysUser'].includes(entityType);
  const canRead = useResourcePermission(formalAssignmentCancellation ? 'Person.Read' : `${entityType}.Read`);
  let actionPermission = `${entityType}.${operationType}`;
  if (formalAssignmentCancellation) {
    actionPermission = 'Person.CancelOrganizationalSchedule';
  } else if ((entityType === 'SysGroup' || entityType === 'SysRole') && operationType === 'UpdateSystemAssignments') {
    actionPermission = 'SysUser.UpdateSystemAssignments';
  } else if (entityType === 'SysRole' && operationType === 'UpdateSystemGroups') {
    actionPermission = 'SysGroup.UpdateSystemRoles';
  }
  const canOperateAction = useResourcePermission(actionPermission);
  const canConfigureConnectorOperations = useResourcePermission('Connector.ConfigureOperations');
  const canConfigureTechnicalOperations = useResourcePermission(`${entityType}.ConfigureOperations`);
  const canOperate = canOperateAction || operationType === 'UpdateAttributes'
    && (entityType === 'Connector' && canConfigureConnectorOperations
      || ['TechnicalRole', 'TechnicalPermission'].includes(entityType) && canConfigureTechnicalOperations);
  const query = useQuery<{ actionPolicies?: OperationPolicy[] }>({
    queryKey: scoped ? [...actionExecutionPoliciesQueryKey, entityType] : actionExecutionPoliciesQueryKey,
    queryFn: ({ signal }) => scoped
      ? api.raw<{ actionPolicies: OperationPolicy[] }>(`/api/resource-operation-policies/${entityType}`, { signal })
      : getAccessApprovalPolicy(signal),
    enabled: enabled && (!scoped || canRead && canOperate),
    staleTime: 0,
    gcTime: 0,
    refetchOnMount: 'always',
    retry: false,
    // La política es configuración, no estado de una tarea gobernada. Se
    // invalida explícitamente al modificar Gobierno y al recuperar foco o
    // conexión; un evento SignalR de ejecución no debe refrescarla.
    meta: queryErrorNotification('No se pudo consultar la política de ejecución'),
  });

  const policy = useMemo<OperationPolicy | undefined>(
    () => (!scoped || canRead && canOperate) ? query.data?.actionPolicies?.find(
      (item) => item.entityType === entityType && item.operationType === operationType,
    ) : undefined,
    [canOperate, canRead, entityType, operationType, query.data?.actionPolicies, scoped],
  );
  const missingPolicyError = query.isSuccess && (!scoped || canRead && canOperate) && !policy
    ? new Error(`No se encontró la política efectiva para ${entityType}/${operationType}.`)
    : null;
  const error = query.error instanceof Error ? query.error : missingPolicyError;

  if (missingPolicyError)
    console.log(missingPolicyError);

  return {
    mode: policy?.mode,
    requiredApprovalCount: policy?.requiredApprovalCount,
    operationReasonMode: policy?.operationReasonMode,
    operationReasonRequiredByApproval: policy?.operationReasonRequiredByApproval,
    isLoading: query.isFetching,
    isReady: Boolean(policy) && !error && !query.isFetching,
    error,
  };
}
