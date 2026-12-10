export interface ApprovalAssigneeDefinition {
  userId: string | null;
  groupId: string | null;
  label: string;
  sourceId?: string;
  sourcesByStructureType?: Record<ApprovalStructureType, string>;
}

export type ApprovalDecisionMode = 'All' | 'Any';

export interface ApprovalLevelDefinition extends ApprovalAssigneeDefinition {
  levelId?: string;
  approvers?: ApprovalAssigneeDefinition[];
  decisionMode?: ApprovalDecisionMode;
}

export function approvalAssigneeForRequest(value: ApprovalAssigneeDefinition): ApprovalAssigneeDefinition {
  const sources = value.sourcesByStructureType;
  return {
    userId: value.userId ?? null,
    groupId: value.groupId ?? null,
    label: value.label ?? '',
    ...(value.sourceId != null ? { sourceId: value.sourceId } : {}),
    ...(sources != null
      ? {
          sourcesByStructureType: {
            Tribe: sources.Tribe ?? '',
            Squad: sources.Squad ?? '',
            Chapter: sources.Chapter ?? '',
            Guild: sources.Guild ?? '',
          },
        }
      : {}),
  };
}

export function approvalLevelForRequest(value: ApprovalLevelDefinition): ApprovalLevelDefinition {
  return {
    ...approvalAssigneeForRequest(value),
    ...(value.levelId != null ? { levelId: value.levelId } : {}),
    ...(value.approvers != null
      ? { approvers: value.approvers.map(approvalAssigneeForRequest) }
      : {}),
    ...(value.decisionMode != null ? { decisionMode: value.decisionMode } : {}),
  };
}

export function approvalFlowForRequest(value: ApprovalPolicyFlow): ApprovalPolicyFlow {
  return {
    id: value.id,
    name: value.name,
    operations: [...value.operations],
    levels: value.levels.map(approvalLevelForRequest),
  };
}

export function approvalAssignees(level: ApprovalLevelDefinition): ApprovalAssigneeDefinition[] {
  if (level.approvers) return level.approvers.map(approvalAssigneeForRequest);
  if (!approvalAssigneeKey(level)) return [];
  return [approvalAssigneeForRequest(level)];
}

export function hasContextualApprovers(level: ApprovalLevelDefinition) {
  return approvalAssignees(level).some(approver => approver.sourceId || approver.sourcesByStructureType);
}

export function approvalModeLabel(mode?: ApprovalDecisionMode) {
  return mode === 'Any' ? 'Una aprobación' : 'Todas las aprobaciones';
}

export function approvalAssigneeType(approver: ApprovalAssigneeDefinition) {
  if (approver.userId) return 'Usuario';
  if (approver.groupId) return 'Grupo';
  return 'Responsable';
}

export type ApprovalStructureType = 'Tribe' | 'Squad' | 'Chapter' | 'Guild';
export const approvalStructureTypes: ApprovalStructureType[] = ['Tribe', 'Squad', 'Chapter', 'Guild'];

export interface ApprovalPolicyFlow {
  id: string;
  name: string;
  operations: string[];
  levels: ApprovalLevelDefinition[];
}

export const sharedApprovalFlowId = '00000000-0000-0000-0000-000000000000';

export interface ApprovalFlowContext {
  entityType: string;
  operations: readonly string[];
  operationLabels?: readonly string[];
  flowName: string;
}

export const MAX_APPROVAL_LEVELS = 10;

export function approvalSubjectKey(type: 'User' | 'Group', id: string) {
  return `${type}:${id.trim().toLowerCase()}`;
}

export function normalizeApprovalSubjectKey(key: string) {
  const separator = key.indexOf(':');
  if (separator < 0) return key.trim().toLowerCase();
  const rawType = key.slice(0, separator).trim().toLowerCase();
  const type = rawType === 'user' ? 'User' : rawType === 'group' ? 'Group' : key.slice(0, separator).trim();
  return `${type}:${key.slice(separator + 1).trim().toLowerCase()}`;
}

export function approvalAssigneeKey(level: ApprovalAssigneeDefinition) {
  if (level.userId) return approvalSubjectKey('User', level.userId);
  if (level.groupId) return approvalSubjectKey('Group', level.groupId);
  if (level.sourceId) return `Responsible:${level.sourceId}`;
  if (level.sourcesByStructureType) return 'Responsible:Structure.ByType';
  return null;
}

export function approvalLevelKey(level: ApprovalLevelDefinition) {
  const approvers = approvalAssignees(level);
  const keys = approvers.map(approvalAssigneeKey);
  return approvers.length && keys.every(Boolean) && new Set(keys).size === keys.length
    && approvers.every(approver => !approver.sourcesByStructureType
      || approvalStructureTypes.every(type => approver.sourcesByStructureType?.[type]))
    ? keys.join('|') : null;
}

export function approvalLevelUsers(level: ApprovalLevelDefinition) {
  return approvalAssignees(level).flatMap(approver => approver.userId ? [approvalSubjectKey('User', approver.userId)] : []);
}

export function approvalLevelsHaveRepeatedUsers(levels: ApprovalLevelDefinition[]) {
  const assignedKeys = levels.flatMap(approvalLevelUsers);
  return new Set(assignedKeys).size !== assignedKeys.length;
}

export function approvalLevelsAreValid(levels: ApprovalLevelDefinition[]) {
  return levels.length > 0
    && levels.length <= MAX_APPROVAL_LEVELS
    && levels.every(level => Boolean(approvalLevelKey(level)))
    && !approvalLevelsHaveRepeatedUsers(levels);
}

export interface ApproverSearchItem {
  id: string;
  type: 'User' | 'Group';
  name: string;
  description: string;
  isActive: boolean;
}

export interface ApproverSearchPage {
  items: ApproverSearchItem[];
  total: number;
  page: number;
  pageSize: number;
}
