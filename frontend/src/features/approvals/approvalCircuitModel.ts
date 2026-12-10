import {
  approvalAssignees,
  approvalLevelKey,
  approvalLevelsAreValid,
  type ApprovalLevelDefinition,
  type ApprovalPolicyFlow,
} from './approvalTypes';

export interface ApprovalOperationOption {
  value: string;
  label: string;
}

function orderedOperations(values: readonly string[], operations: readonly ApprovalOperationOption[]) {
  const selected = new Set(values);
  return operations.flatMap(operation => selected.has(operation.value) ? [operation.value] : []);
}

export function approvalCircuitCoverageIsValid(
  flows: readonly ApprovalPolicyFlow[],
  operations: readonly ApprovalOperationOption[],
) {
  return flows.length > 0
    && flows.every(flow => flow.operations.length > 0)
    && approvalCircuitAssignmentIsComplete(flows, operations);
}

function approvalCircuitAssignmentIsComplete(
  flows: readonly ApprovalPolicyFlow[],
  operations: readonly ApprovalOperationOption[],
) {
  const expected = operations.map(operation => operation.value);
  const assigned = flows.flatMap(flow => flow.operations);
  return assigned.length === expected.length
    && new Set(assigned).size === assigned.length
    && expected.every(operation => assigned.includes(operation));
}

export function approvalFlowsAreValid(flows: readonly ApprovalPolicyFlow[], operationValues: readonly string[]) {
  const operations = operationValues.map(value => ({ value, label: value }));
  return approvalCircuitCoverageIsValid(flows, operations)
    && flows.every(flow => flow.name.trim() && approvalLevelsAreValid(flow.levels));
}

export function approvalFlowsValidationMessage(
  flows: readonly ApprovalPolicyFlow[],
  operationValues: readonly string[],
) {
  const operations = operationValues.map(value => ({ value, label: value }));
  if (!approvalCircuitCoverageIsValid(flows, operations)) {
    return 'La distribución de operaciones entre los circuitos no es válida.';
  }
  const invalidIndex = flows.findIndex(flow => !flow.name.trim() || !approvalLevelsAreValid(flow.levels));
  if (invalidIndex < 0) return undefined;
  const circuit = approvalCircuitDisplayName(flows[invalidIndex], invalidIndex === 0);
  return `Debe configurar los aprobadores del ${circuit.charAt(0).toLocaleLowerCase('es')}${circuit.slice(1)}.`;
}

export function approvalCircuitName(values: readonly string[], operations: readonly ApprovalOperationOption[]) {
  const labels = orderedOperations(values, operations)
    .map(value => operations.find(operation => operation.value === value)?.label ?? value);
  if (labels.length <= 2) return labels.join(' y ');
  return `${labels[0]}, ${labels[1]} y ${labels.length - 2} más`;
}

export function approvalCircuitDisplayName(flow: ApprovalPolicyFlow, primary = false) {
  if (primary) return 'Circuito primario';
  if (flow.operations.length === 0) return 'Circuito sin operaciones';
  return `Circuito para ${flow.name}`;
}

export function approvalCircuitOptionLabel(flow: ApprovalPolicyFlow, primary = false) {
  return approvalCircuitDisplayName(flow, primary);
}

function withCanonicalOperations(
  flow: ApprovalPolicyFlow,
  values: readonly string[],
  operations: readonly ApprovalOperationOption[],
): ApprovalPolicyFlow {
  const canonical = orderedOperations(values, operations);
  return { ...flow, name: approvalCircuitName(canonical, operations), operations: canonical };
}

export function reconcileApprovalCircuits(
  flows: readonly ApprovalPolicyFlow[] | undefined,
  operations: readonly ApprovalOperationOption[],
) {
  if (!flows?.some(flow => flow.operations.length > 0)) return flows ? [...flows] : undefined;
  if (operations.length === 0) return [];

  const selectedValues = new Set(operations.map(operation => operation.value));
  const retained = flows.flatMap(flow => {
    const retainedOperations = flow.operations.filter(operation => selectedValues.has(operation));
    return retainedOperations.length > 0
      ? [withCanonicalOperations(flow, retainedOperations, operations)]
      : [];
  });
  const assigned = new Set(retained.flatMap(flow => flow.operations));
  const added = operations.flatMap(operation => assigned.has(operation.value) ? [] : [operation.value]);

  if (retained.length === 0) {
    const template = flows[0];
    return template ? [withCanonicalOperations(template, added, operations)] : [];
  }
  if (added.length === 0) return retained;
  return retained.map((flow, index) => index === 0
    ? withCanonicalOperations(flow, [...flow.operations, ...added], operations)
    : flow);
}

export function approvalCircuitsRemovedBySelection(
  flows: readonly ApprovalPolicyFlow[] | undefined,
  operationValues: readonly string[],
) {
  if (!flows) return [];
  const selected = new Set(operationValues);
  return flows.filter(flow => flow.operations.length > 0
    && !flow.operations.some(operation => selected.has(operation)));
}

function mergeApprovalLevels(
  targetLevels: readonly ApprovalLevelDefinition[],
  sourceLevels: readonly ApprovalLevelDefinition[],
) {
  const result: ApprovalLevelDefinition[] = [];
  const seenLevelKeys = new Set<string>();
  const seenUserIds = new Set<string>();

  for (const level of [...targetLevels, ...sourceLevels]) {
    const originalKey = approvalLevelKey(level);
    if (originalKey && seenLevelKeys.has(originalKey)) continue;

    const assignees = approvalAssignees(level).filter(assignee => {
      if (!assignee.userId) return true;
      return !seenUserIds.has(assignee.userId.trim().toLocaleLowerCase('en-US'));
    });
    if (assignees.length === 0) continue;

    assignees.forEach(assignee => {
      if (assignee.userId) seenUserIds.add(assignee.userId.trim().toLocaleLowerCase('en-US'));
    });
    const mergedLevel = assignees.length === approvalAssignees(level).length
      ? level
      : {
        ...level,
        userId: null,
        groupId: null,
        label: assignees.map(assignee => assignee.label).join(', '),
        approvers: assignees,
      };
    const mergedKey = approvalLevelKey(mergedLevel);
    if (mergedKey) seenLevelKeys.add(mergedKey);
    result.push(mergedLevel);
  }
  return result;
}

export function createApprovalCircuit(
  flows: readonly ApprovalPolicyFlow[],
  selectedOperations: readonly string[],
  newId: string,
  operations: readonly ApprovalOperationOption[],
) {
  if (!approvalCircuitCoverageIsValid(flows, operations) || flows.some(flow => flow.id === newId)) return null;
  const selected = new Set(selectedOperations);
  if (selected.size === 0 || [...selected].some(operation =>
    !flows.some(flow => flow.operations.includes(operation)))) return null;
  if (flows.some(flow => flow.operations.length > 0
    && flow.operations.every(operation => selected.has(operation)))) return null;

  const created: ApprovalPolicyFlow = {
    id: newId,
    name: approvalCircuitName([...selected], operations),
    operations: orderedOperations([...selected], operations),
    levels: [{ userId: null, groupId: null, label: '' }],
  };
  const result = [
    ...flows.map(flow => withCanonicalOperations(
      flow,
      flow.operations.filter(operation => !selected.has(operation)),
      operations,
    )),
    created,
  ];
  return approvalCircuitCoverageIsValid(result, operations) ? result : null;
}

export function replaceApprovalCircuitOperations(
  flows: readonly ApprovalPolicyFlow[],
  circuitId: string,
  selectedOperations: readonly string[],
  operations: readonly ApprovalOperationOption[],
  removedOperationsTargetId?: string,
) {
  if (!approvalCircuitCoverageIsValid(flows, operations)) return null;
  const edited = flows.find(flow => flow.id === circuitId);
  const selected = new Set(selectedOperations);
  if (!edited || selected.size === 0
    || [...selected].some(operation => !operations.some(option => option.value === operation))) return null;

  const removed = edited.operations.filter(operation => !selected.has(operation));
  const target = removed.length > 0
    ? flows.find(flow => flow.id === removedOperationsTargetId && flow.id !== edited.id)
    : undefined;
  if (removed.length > 0 && !target) return null;
  const result = flows.map(flow => {
    if (flow.id === edited.id) return withCanonicalOperations(flow, [...selected], operations);
    const retained = flow.operations.filter(operation => !selected.has(operation));
    return withCanonicalOperations(
      flow,
      flow.id === target?.id ? [...retained, ...removed] : retained,
      operations,
    );
  });
  return approvalCircuitCoverageIsValid(result, operations) ? result : null;
}

export function deleteApprovalCircuit(
  flows: readonly ApprovalPolicyFlow[],
  sourceId: string,
  operations: readonly ApprovalOperationOption[],
) {
  if (!approvalCircuitCoverageIsValid(flows, operations)) return null;
  const primary = flows[0];
  const source = flows.find(flow => flow.id === sourceId);
  if (!primary || !source || source.id === primary.id || flows.length <= 1) return null;
  const result = flows
    .filter(flow => flow.id !== sourceId)
    .map(flow => flow.id === primary.id
      ? withCanonicalOperations(flow, [...flow.operations, ...source.operations], operations)
      : flow);
  return approvalCircuitCoverageIsValid(result, operations) ? result : null;
}

export function mergeApprovalCircuits(
  flows: readonly ApprovalPolicyFlow[],
  sourceId: string,
  targetId: string,
  operations: readonly ApprovalOperationOption[],
) {
  if (!approvalCircuitCoverageIsValid(flows, operations)) return null;
  const source = flows.find(flow => flow.id === sourceId);
  const target = flows.find(flow => flow.id === targetId);
  if (!source || !target || source.id === target.id) return null;
  const mergedLevels = mergeApprovalLevels(target.levels, source.levels);
  if (!approvalLevelsAreValid(mergedLevels)) return null;
  const result = flows
    .filter(flow => flow.id !== source.id)
    .map(flow => flow.id === target.id
      ? {
        ...withCanonicalOperations(flow, [...flow.operations, ...source.operations], operations),
        levels: mergedLevels,
      }
      : flow);
  return approvalCircuitCoverageIsValid(result, operations) ? result : null;
}

export function canSplitApprovalCircuit(flow: ApprovalPolicyFlow, lockedOperations: ReadonlySet<string>) {
  return flow.operations.length > 1
    && flow.operations.some(operation => !lockedOperations.has(operation));
}
