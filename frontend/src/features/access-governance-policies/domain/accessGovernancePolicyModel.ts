import { z } from 'zod';
import { approvalFlowsAreValid, approvalFlowsValidationMessage } from '@/features/approvals/approvalCircuitModel';
import type { PolicyModelTaskReceipt } from '@/shared/governed-operations/governancePolicyModel';
import {
  approvalFlowForRequest,
  approvalLevelForRequest,
  approvalLevelsHaveRepeatedUsers,
  approvalLevelKey,
  MAX_APPROVAL_LEVELS,
  type ApprovalLevelDefinition,
  type ApprovalPolicyFlow,
} from '@/features/approvals/approvalTypes';

export type AccessGovernancePolicyStatus = 'Active' | 'Inactive';
export type AccessGovernancePolicyCriticality = '' | 'Low' | 'Medium' | 'High' | 'Critical';

export interface AccessGovernancePolicy {
  approvalLevels?: ApprovalLevelDefinition[];
  flows?: ApprovalPolicyFlow[];
  id: string;
  rowVersion?: string;
  code: string;
  name: string;
  requiredApprovalCount: number;
  requiresEvidence: boolean;
  appliesToGrant: boolean;
  appliesToRevoke: boolean;
  minimumCriticality: AccessGovernancePolicyCriticality;
  technicalPlatformId?: string | null;
  businessApplicationId?: string | null;
  connectorType: string;
  connectorId?: string | null;
  technicalAction: string;
  technicalRoleId?: string | null;
  technicalPermissionId?: string | null;
  status: AccessGovernancePolicyStatus;
  creationPending?: boolean;
  governedTask?: PolicyModelTaskReceipt | null;
  createdAt?: string | null;
  updatedAt?: string | null;
}

export interface AccessGovernancePolicyCatalogOption {
  id: string;
  code?: string;
  name: string;
  technicalPlatformIds?: string[];
}

export interface AccessGovernancePolicyConnectorOption extends AccessGovernancePolicyCatalogOption {
  type: string;
  technicalPlatformId?: string | null;
}

export interface AccessGovernancePolicyTechnicalPermissionOption extends AccessGovernancePolicyCatalogOption {
  businessApplicationId: string;
  connectorId: string;
  action?: string;
}

export interface AccessGovernancePolicyTechnicalRoleOption extends AccessGovernancePolicyCatalogOption {
  businessApplicationId: string | null;
  connectorId: string | null;
  technicalPlatformId: string | null;
}

export interface AccessGovernancePolicyCatalogItem {
  targetId: string;
  code: string;
  name: string;
  businessApplicationId: string | null;
  connectorId: string | null;
  technicalPlatformId?: string | null;
  connectorType: string;
  technicalAction: string;
}

export type AccessGovernancePolicyDraft = Omit<
  AccessGovernancePolicy,
  'id' | 'rowVersion' | 'createdAt' | 'updatedAt' | 'technicalPlatformId' | 'businessApplicationId' | 'connectorId' | 'technicalRoleId' | 'technicalPermissionId' | 'status' | 'creationPending' | 'governedTask'
> & {
  status: AccessGovernancePolicyStatus;
  operationReason?: string;
  technicalPlatformId: string;
  businessApplicationId: string;
  connectorId: string;
  technicalRoleId: string;
  technicalPermissionId: string;
};

export interface EffectiveAccessGovernanceRequirements {
  effectivePolicyName: string;
  requiredApprovalCount: number;
  requiresEvidence: boolean;
}

export interface AccessGovernancePolicyPreview {
  isGlobalScope: boolean;
  matchingTechnicalRoleCount: number;
  matchingTechnicalPermissionCount: number;
  sampleTargets: Array<{ targetType: string; targetId: string; code: string; name: string }>;
  overlappingPolicies: Array<{ policyId: string; code: string; name: string; appliesToGrant: boolean; appliesToRevoke: boolean }>;
  currentGrantRequirements: EffectiveAccessGovernanceRequirements;
  proposedGrantRequirements: EffectiveAccessGovernanceRequirements;
  currentRevokeRequirements: EffectiveAccessGovernanceRequirements;
  proposedRevokeRequirements: EffectiveAccessGovernanceRequirements;
  warnings: Array<{ code: string; message: string }>;
}

export const accessGovernancePolicyCriticalityOptions: ReadonlyArray<{
  value: AccessGovernancePolicyCriticality;
  label: string;
}> = [
  { value: '', label: 'Cualquier criticidad' },
  { value: 'Low', label: 'Baja' },
  { value: 'Medium', label: 'Media' },
  { value: 'High', label: 'Alta' },
  { value: 'Critical', label: 'Crítica' },
];

export const emptyAccessGovernancePolicyDraft: AccessGovernancePolicyDraft = {
  code: '',
  name: '',
  requiredApprovalCount: 0,
  approvalLevels: [],
  requiresEvidence: false,
  appliesToGrant: true,
  appliesToRevoke: true,
  minimumCriticality: '',
  technicalPlatformId: '',
  businessApplicationId: '',
  connectorType: '',
  connectorId: '',
  technicalAction: '',
  technicalRoleId: '',
  technicalPermissionId: '',
  status: 'Active',
};

const nullableApprovalSubjectIdSchema = z.string({
  required_error: 'El nivel no identifica correctamente al usuario o grupo seleccionado.',
  invalid_type_error: 'El aprobador seleccionado tiene un identificador inválido.',
}).uuid('El aprobador seleccionado tiene un identificador inválido.').nullable();

const approvalAssigneeSchema = z.object({
  sourceId: z.string().optional(),
  sourcesByStructureType: z.object({ Tribe: z.string(), Squad: z.string(), Chapter: z.string(), Guild: z.string() }).optional(),
  userId: nullableApprovalSubjectIdSchema,
  groupId: nullableApprovalSubjectIdSchema,
  label: z.string({
    required_error: 'El aprobador seleccionado no tiene un nombre válido.',
    invalid_type_error: 'El nombre del aprobador seleccionado no es válido.',
  }),
});

const approvalLevelSchema = approvalAssigneeSchema.extend({
  approvers: z.array(approvalAssigneeSchema).min(1).optional(),
  decisionMode: z.enum(['All', 'Any']).optional(),
}).superRefine((level, context) => {
  const count = (item: z.infer<typeof approvalAssigneeSchema>) =>
    [item.userId, item.groupId, item.sourceId, item.sourcesByStructureType].filter(Boolean).length;
  if (level.approvers ? count(level) !== 0 || level.approvers.some(item => count(item) !== 1) : count(level) !== 1) {
    context.addIssue({
      code: z.ZodIssueCode.custom,
      message: 'Seleccioná un Usuario, Grupo o Responsable para este nivel.',
      path: ['userId'],
    });
  }
});

export const accessGovernancePolicyDraftSchema: z.ZodType<AccessGovernancePolicyDraft> = z.object({
  operationReason: z.string().max(4000, 'El motivo no puede superar los 4000 caracteres.').optional(),
  code: z.string().trim().min(1, 'El código es obligatorio.').max(128, 'El código no puede superar los 128 caracteres.'),
  name: z.string().trim().min(1, 'El nombre es obligatorio.').max(256, 'El nombre no puede superar los 256 caracteres.'),
  flows: z.array(z.object({ id: z.string().uuid(), name: z.string(), operations: z.array(z.string()), levels: z.array(approvalLevelSchema) })).optional(),
  approvalLevels: z.array(approvalLevelSchema)
    .max(MAX_APPROVAL_LEVELS, `Podés configurar hasta ${MAX_APPROVAL_LEVELS} niveles de aprobación.`)
    .optional(),
  requiredApprovalCount: z.number({
    invalid_type_error: 'Ingresá una cantidad de aprobaciones válida.',
  })
    .finite('Ingresá una cantidad de aprobaciones válida.')
    .int('La cantidad de aprobaciones debe ser un número entero.')
    .min(0, 'La cantidad de aprobaciones no puede ser negativa.')
    .max(MAX_APPROVAL_LEVELS, `Podés configurar hasta ${MAX_APPROVAL_LEVELS} niveles de aprobación.`),
  requiresEvidence: z.boolean(),
  appliesToGrant: z.boolean(),
  appliesToRevoke: z.boolean(),
  minimumCriticality: z.enum(['', 'Low', 'Medium', 'High', 'Critical']),
  technicalPlatformId: z.string(),
  businessApplicationId: z.string(),
  connectorType: z.string().trim().max(64, 'El Tipo de Conector no puede superar los 64 caracteres.'),
  connectorId: z.string(),
  technicalAction: z.string().trim().max(128, 'La Acción Técnica no puede superar los 128 caracteres.'),
  technicalRoleId: z.string(),
  technicalPermissionId: z.string(),
  status: z.enum(['Active', 'Inactive']),
}).superRefine((value, context) => {
  if (value.flows?.some(flow => flow.operations.length)) {
    if (!approvalFlowsAreValid(value.flows, accessPolicyOperations(value)))
      context.addIssue({
        code: z.ZodIssueCode.custom,
        path: ['approvalLevels'],
        message: approvalFlowsValidationMessage(value.flows, accessPolicyOperations(value))
          ?? 'Revisá los circuitos de aprobación.',
      });
  } else if (value.requiredApprovalCount > 0 && (!value.approvalLevels?.length || value.approvalLevels.some(level => !approvalLevelKey(level)))) {
    context.addIssue({
      code: z.ZodIssueCode.custom,
      message: 'Seleccioná un aprobador en cada nivel.',
      path: ['approvalLevels'],
    });
  }
  if (approvalLevelsHaveRepeatedUsers(value.approvalLevels ?? [])) {
    context.addIssue({
      code: z.ZodIssueCode.custom,
      message: 'El mismo usuario no puede asignarse a más de un nivel.',
      path: ['approvalLevels'],
    });
  }
  if (!value.appliesToGrant && !value.appliesToRevoke) {
    context.addIssue({
      code: z.ZodIssueCode.custom,
      message: 'La política debe aplicar al otorgamiento, a la revocación o a ambas operaciones.',
      path: ['appliesToGrant'],
    });
  }
  if (value.technicalRoleId && value.technicalPermissionId) {
    context.addIssue({
      code: z.ZodIssueCode.custom,
      message: 'La política no puede seleccionar simultáneamente un Rol Técnico y un Permiso Técnico.',
      path: ['technicalPermissionId'],
    });
  }
  if (value.technicalRoleId && value.technicalAction) {
    context.addIssue({
      code: z.ZodIssueCode.custom,
      message: 'Una política dirigida a un Rol Técnico no puede seleccionar una Acción Técnica.',
      path: ['technicalAction'],
    });
  }
});

export function accessGovernancePolicyDraftFrom(policy?: AccessGovernancePolicy): AccessGovernancePolicyDraft {
  if (!policy) return { ...emptyAccessGovernancePolicyDraft };
  return {
    code: policy.code,
    name: policy.name,
    requiredApprovalCount: policy.requiredApprovalCount,
    flows: policy.flows,
    approvalLevels: (policy.approvalLevels ?? []).map(level => ({
      ...level,
      userId: level.userId ?? null,
      groupId: level.groupId ?? null,
      label: level.label ?? '',
    })),
    requiresEvidence: policy.requiresEvidence,
    appliesToGrant: policy.appliesToGrant,
    appliesToRevoke: policy.appliesToRevoke,
    minimumCriticality: policy.minimumCriticality,
    technicalPlatformId: policy.technicalPlatformId ? String(policy.technicalPlatformId) : '',
    businessApplicationId: policy.businessApplicationId ? String(policy.businessApplicationId) : '',
    connectorType: policy.connectorType ?? '',
    connectorId: policy.connectorId ? String(policy.connectorId) : '',
    technicalAction: policy.technicalAction ?? '',
    technicalRoleId: policy.technicalRoleId ? String(policy.technicalRoleId) : '',
    technicalPermissionId: policy.technicalPermissionId ? String(policy.technicalPermissionId) : '',
    status: policy.creationPending ? 'Inactive' : policy.status,
  };
}

export function accessGovernancePolicyPayloadFrom(draft: AccessGovernancePolicyDraft) {
  const { operationReason: _reason, ...definition } = draft;
  return {
    ...definition,
    code: draft.code.trim().toUpperCase(),
    name: draft.name.trim(),
    connectorType: draft.connectorType.trim(),
    technicalAction: draft.technicalAction.trim(),
    requiredApprovalCount: Math.max((draft.approvalLevels ?? []).length, ...(draft.flows ?? []).map(flow => flow.levels.length)),
    approvalLevels: (draft.approvalLevels ?? []).map(approvalLevelForRequest),
    flows: draft.flows?.filter(flow => flow.operations.length > 0).map(approvalFlowForRequest) ?? [],
    technicalPlatformId: draft.technicalPlatformId || null,
    businessApplicationId: draft.businessApplicationId || null,
    connectorId: draft.connectorId || null,
    technicalRoleId: draft.technicalRoleId || null,
    technicalPermissionId: draft.technicalPermissionId || null,
    status: draft.status,
  };
}

export function accessGovernancePolicyCatalogLabel(item?: Pick<AccessGovernancePolicyCatalogOption, 'code' | 'name'>) {
  if (!item) return '';
  return item.code ? `${item.code} · ${item.name}` : item.name;
}

export function isGlobalAccessGovernancePolicy(policy: Pick<AccessGovernancePolicy,
  'technicalPlatformId' | 'businessApplicationId' | 'connectorType' | 'connectorId'
  | 'technicalAction' | 'technicalRoleId' | 'technicalPermissionId'>) {
  return !policy.technicalPlatformId
    && !policy.businessApplicationId
    && !policy.connectorType
    && !policy.connectorId
    && !policy.technicalAction
    && !policy.technicalRoleId
    && !policy.technicalPermissionId;
}

export function accessPolicyOperations(policy: Pick<AccessGovernancePolicy, 'appliesToGrant' | 'appliesToRevoke'>) {
  return [...(policy.appliesToGrant ? ['Grant'] : []), ...(policy.appliesToRevoke ? ['Revoke'] : [])];
}
