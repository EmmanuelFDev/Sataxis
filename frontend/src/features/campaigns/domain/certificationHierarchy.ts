import type { EntityId } from '@/shared/entityId';
import { normalizeSearchText } from '@/shared/utils/textSearch';
import type { AnyRecord } from '../../../utils/display';

export type CertificationHierarchyNodeType =
  | 'TechnicalPlatform'
  | 'Application'
  | 'OrganizationUnit'
  | 'Position'
  | 'LaborRole'
  | 'Person';

export type CertificationHierarchyPersonState = 'ok' | 'deviation' | 'incomplete' | 'noApplicable';

export type CertificationHierarchyStatistics = {
  people: number;
  ok: number;
  deviation: number;
  coverageIncomplete: number;
  okPercentage: number;
  deviationPercentage: number;
  coverageIncompletePercentage: number;
  noApplicableAccess: number;
  noApplicableAccessPercentage: number;
  accesses: number;
  evaluatedAccesses: number;
  compliantAccesses: number;
  findings: number;
  notEvaluableAccesses: number;
};

export type CertificationHierarchyPerson = {
  id: EntityId;
  employeeNumber: string;
  accounts: string[];
  state: CertificationHierarchyPersonState;
};

export type CertificationHierarchyNode = {
  key: string;
  type: CertificationHierarchyNodeType;
  code: string;
  name: string;
  isAdditionalLaborRoleGroup: boolean;
  statistics: CertificationHierarchyStatistics;
  children: CertificationHierarchyNode[];
  person?: CertificationHierarchyPerson;
};

export type CertificationHierarchyRemoteNode = Omit<CertificationHierarchyNode, 'children'> & {
  hasChildren: boolean;
};

export type CertificationHierarchyNodePage = {
  runId: EntityId;
  parentKey: string;
  page: number;
  pageSize: number;
  totalCount: number;
  parentFound: boolean;
  items: CertificationHierarchyRemoteNode[];
};

export type CertificationHierarchyPersonRoute = {
  routeKey: string;
  personPublicId: EntityId;
  personName: string;
  employeeNumber: string;
  accounts: string[];
  state: CertificationHierarchyPersonState;
  path: CertificationHierarchyRemoteNode[];
};

export type CertificationHierarchyPersonSearchPage = {
  runId: EntityId | '';
  query: string;
  page: number;
  pageSize: number;
  totalCount: number;
  items: CertificationHierarchyPersonRoute[];
};

export type CertificationOrphanAccountRow = {
  key: string;
  technicalPlatformName: string;
  applicationName: string;
  accountName: string;
  state: CertificationHierarchyPersonState;
  accesses: number;
  findings: number;
  notEvaluableAccesses: number;
};

export type CertificationOrphanAccountPage = {
  runId: EntityId;
  page: number;
  pageSize: number;
  totalCount: number;
  items: CertificationOrphanAccountRow[];
};

export type CertificationTechnicalRolePathStep = {
  code: string;
  name: string;
  relationKindToNext?: string | null;
};

export type CertificationEffectiveCapabilitySnapshot = {
  code: string;
  name: string;
  criticality: string;
  paths: CertificationTechnicalRolePathStep[][];
};

export type CertificationQueryOperationSnapshot = {
  operationType: string;
  connectorCode: string;
  connectorName: string;
  executionMode: string;
  configurationSource: string;
  targetScope: string;
  timeoutSeconds: number;
  maxRetries: number;
  idempotencyMode: string;
  commandTemplateHash: string;
};

export type CertificationFulfillmentTargetSnapshot = {
  targetKind: string;
  code: string;
  name: string;
  queryOperation?: CertificationQueryOperationSnapshot | null;
};

export type CertificationTechnicalRoleOperationSnapshot = {
  code: string;
  name: string;
  materializationMode: string;
  effectiveTargetScope: string;
  queryOperation: CertificationQueryOperationSnapshot;
};

export type CertificationTechnicalRoleResolutionSnapshot = {
  rootRoleCode: string;
  rootRoleName: string;
  operationType: string;
  resolutionFingerprint: string;
  targetKind: string;
  targetPaths: CertificationTechnicalRolePathStep[][];
  roleOperations: CertificationTechnicalRoleOperationSnapshot[];
  warnings: string[];
};

export type CertificationHierarchyAccessView = {
  key: string;
  accountName: string;
  accessKind: string;
  accessCode: string;
  accessDisplayName: string;
  accessComparisonResult: string;
  expected: boolean;
  observed: boolean;
  criticality: string;
  recommendation: string;
  evaluationExplanation: string;
  evidenceAvailable: boolean;
  certificationItemId?: EntityId | null;
  fulfillmentTarget?: CertificationFulfillmentTargetSnapshot | null;
  effectiveCapabilities?: CertificationEffectiveCapabilitySnapshot[] | null;
  technicalRoleResolutions?: CertificationTechnicalRoleResolutionSnapshot[] | null;
  evaluationReasonCode?: string;
  connectorName?: string;
  recipientResolution?: {
    status: string;
    reasonCode: string;
    businessApplicationId: EntityId;
    businessApplicationCode: string;
    businessApplicationName: string;
    connectorId: EntityId;
    connectorCode: string;
    connectorName: string;
    candidateCount: number;
    accountId?: EntityId | null;
    accountName: string;
    relatedDeviationId?: EntityId | null;
  } | null;
};

export type CertificationItemAnnotation = {
  annotationNumber: number;
  comment: string;
  createdAt: string;
  createdBy: string;
  hasAttachment: boolean;
  fileName: string;
  contentType: string;
  fileSize: number;
  contentHash: string;
};

export type CertificationHierarchyPersonAccessDetail = {
  runId: EntityId;
  nodeKey: string;
  personPublicId: EntityId;
  personName: string;
  employeeNumber: string;
  technicalPlatformName: string;
  applicationName: string;
  metrics: {
    status: 'CertifiedWithoutFindings' | 'WithFindings' | 'CoverageIncomplete' | 'NoApplicableAccess';
    totalItems: number;
    evaluatedCount: number;
    compliantCount: number;
    findingCount: number; accountFindingCount?: number; totalDeviationCount?: number;
    notEvaluableCount: number;
    evidenceComplete: boolean;
    withoutApplicableAccess: boolean;
    notApplicableCount?: number;
    evaluationCoverage?: 'Complete' | 'PartiallyEvaluated' | 'NotEvaluable' | 'NoApplicableAccess';
    sourceEvidenceComplete?: boolean;
    recipientCoverageComplete?: boolean;
  };
  accesses: CertificationHierarchyAccessView[];
  maxEvidenceAttachmentBytes: number;
};

type EvaluationOutcome = 'compliant' | 'finding' | 'notEvaluable' | 'neutral';

type EvaluationEntry = {
  key: string;
  row: AnyRecord;
  outcome: EvaluationOutcome;
};

type PersonContext = {
  id: EntityId;
  name: string;
  employeeNumber: string;
  source: AnyRecord;
};

type ApplicationGroup = {
  key: string;
  code: string;
  name: string;
  connectorKeys: Set<string>;
  evaluations: EvaluationEntry[];
};

type PlatformGroup = {
  key: string;
  code: string;
  name: string;
  applications: Map<string, ApplicationGroup>;
};

type PlacementSegment = {
  key: string;
  type: 'OrganizationUnit' | 'Position' | 'LaborRole';
  code: string;
  name: string;
  additional?: boolean;
};

type MutableHierarchyNode = Omit<CertificationHierarchyNode, 'statistics' | 'children'> & {
  children: Map<string, MutableHierarchyNode>;
  personStates: Map<EntityId, CertificationHierarchyPersonState>;
  accessOutcomes: Map<string, EvaluationOutcome>;
};

const hierarchyCollator = new Intl.Collator('es', { numeric: true, sensitivity: 'base' });

export function buildCertificationHierarchy(
  evaluations: AnyRecord[],
  personResults: unknown[],
  technicalScopeApplications: unknown[] = [],
  _evidenceSources: unknown[] = [],
): CertificationHierarchyNode[] {
  const people = personResults
    .map(value => personContext(value))
    .filter((person): person is PersonContext => person !== null);
  const platforms = groupTechnicalScope(evaluations, technicalScopeApplications);
  const roots = new Map<string, MutableHierarchyNode>();
  for (const platform of platforms.values()) {
    const platformNode = getOrAddNode(roots, {
      key: platform.key,
      type: 'TechnicalPlatform',
      code: platform.code,
      name: platform.name,
    });

    for (const application of platform.applications.values()) {
      const applicationNode = getOrAddNode(platformNode.children, {
        key: application.key,
        type: 'Application',
        code: application.code,
        name: application.name,
      });
      for (const person of people) {
        const personEvaluations = application.evaluations.filter(entry => evaluationMatchesPerson(entry.row, person));
        const state = stateFor(personEvaluations);
        observe(platformNode, person.id, state, personEvaluations);
        observe(applicationNode, person.id, state, personEvaluations);
        const accounts = [...new Set(personEvaluations.map(entry => firstText(entry.row, 'accountName', 'AccountName')).filter(Boolean))]
          .sort(hierarchyCollator.compare);

        for (const placement of placementsFor(person.source)) {
          let parent = applicationNode;
          for (const segment of placement) {
            parent = getOrAddNode(parent.children, {
              key: segment.key,
              type: segment.type,
              code: segment.code,
              name: segment.name,
              isAdditionalLaborRoleGroup: segment.additional,
            });
            observe(parent, person.id, state, personEvaluations);
          }
          const personNode = getOrAddNode(parent.children, {
            key: `person:${person.id}`,
            type: 'Person',
            code: person.employeeNumber,
            name: person.name,
            person: {
              id: person.id,
              employeeNumber: person.employeeNumber,
              accounts,
              state,
            },
          });
          observe(personNode, person.id, state, personEvaluations);
        }
      }
    }
  }

  return [...roots.values()].map(finalizeNode).sort(compareNodes);
}

export function buildCertificationOrphanAccounts(
  evaluations: AnyRecord[],
  technicalScopeApplications: unknown[] = [],
): CertificationOrphanAccountRow[] {
  const scopedApplications = groupTechnicalScope(evaluations, technicalScopeApplications);
  const groups = new Map<string, { platform: string; application: string; account: string; outcomes: Map<string, EvaluationOutcome> }>();
  for (const platform of scopedApplications.values()) {
    for (const application of platform.applications.values()) {
      for (const entry of application.evaluations) {
        const comparison = firstText(entry.row, 'accessComparisonResult', 'AccessComparisonResult');
        const hasPerson = validEntityId(firstText(entry.row, 'personPublicId', 'PersonPublicId', 'personId', 'PersonId', 'id', 'Id')) !== null;
        const hasPersonReference = hasPerson
          || Boolean(firstText(entry.row, 'employeeNumber', 'EmployeeNumber', 'personName', 'PersonName'));
        if (comparison.toLowerCase() !== 'orphan' && hasPersonReference) continue;
        const account = firstText(entry.row, 'accountName', 'AccountName') || 'Cuenta sin nombre';
        const key = `${platform.key}|${application.key}|${normalizeKey(account)}`;
        const group = groups.get(key) ?? {
          platform: platform.name,
          application: application.name,
          account,
          outcomes: new Map<string, EvaluationOutcome>(),
        };
        group.outcomes.set(entry.key, entry.outcome);
        groups.set(key, group);
      }
    }
  }

  return [...groups.entries()].map(([key, group]): CertificationOrphanAccountRow => {
    const outcomes = [...group.outcomes.values()];
    const findings = outcomes.filter(outcome => outcome === 'finding').length;
    const notEvaluableAccesses = outcomes.filter(outcome => outcome === 'notEvaluable').length;
    return {
      key,
      technicalPlatformName: group.platform,
      applicationName: group.application,
      accountName: group.account,
      state: notEvaluableAccesses > 0 ? 'incomplete' : findings > 0 ? 'deviation' : 'ok',
      accesses: outcomes.filter(outcome => outcome !== 'neutral').length,
      findings,
      notEvaluableAccesses,
    };
  }).sort((left, right) => hierarchyCollator.compare(left.technicalPlatformName, right.technicalPlatformName)
    || hierarchyCollator.compare(left.applicationName, right.applicationName)
    || hierarchyCollator.compare(left.accountName, right.accountName));
}

export function searchCertificationHierarchyPeople(
  runId: string,
  hierarchy: CertificationHierarchyNode[],
  query: string,
  requestedPage = 1,
  requestedPageSize = 25,
): CertificationHierarchyPersonSearchPage {
  const normalizedQuery = normalizeKey(query);
  const pageSize = Math.min(50, Math.max(1, Math.trunc(requestedPageSize) || 25));
  const routes: CertificationHierarchyPersonRoute[] = [];
  if (normalizedQuery) collectPersonRoutes(hierarchy, [], normalizedQuery, routes);
  routes.sort((left, right) => hierarchyCollator.compare(left.personName, right.personName)
    || hierarchyCollator.compare(left.employeeNumber, right.employeeNumber)
    || hierarchyCollator.compare(left.routeKey, right.routeKey));
  const totalPages = Math.max(1, Math.ceil(routes.length / pageSize));
  const page = Math.min(Math.max(1, Math.trunc(requestedPage) || 1), totalPages);
  return {
    runId: runId ? runId : '',
    query: query.trim(),
    page,
    pageSize,
    totalCount: routes.length,
    items: routes.slice((page - 1) * pageSize, page * pageSize),
  };
}

function groupTechnicalScope(evaluations: AnyRecord[], technicalScopeApplications: unknown[]) {
  const platforms = new Map<string, PlatformGroup>();
  const register = (row: AnyRecord, evaluation?: EvaluationEntry) => {
    const platformCode = firstText(row, 'technicalPlatformCode', 'TechnicalPlatformCode');
    const platformName = firstText(row, 'technicalPlatformName', 'TechnicalPlatformName') || platformCode || 'Plataforma sin nombre';
    const platformKey = entityKey('platform', row, ['technicalPlatformPublicId', 'TechnicalPlatformPublicId'], platformCode, platformName);
    const applicationCode = firstText(row, 'applicationCode', 'ApplicationCode', 'businessApplicationCode', 'BusinessApplicationCode');
    const applicationName = firstText(row, 'applicationName', 'ApplicationName') || applicationCode || 'Aplicación sin nombre';
    const applicationKey = entityKey('application', row, ['businessApplicationPublicId', 'BusinessApplicationPublicId', 'applicationPublicId', 'ApplicationPublicId'], applicationCode, applicationName);
    const platform = platforms.get(platformKey) ?? { key: platformKey, code: platformCode, name: platformName, applications: new Map<string, ApplicationGroup>() };
    const application = platform.applications.get(applicationKey) ?? { key: applicationKey, code: applicationCode, name: applicationName, connectorKeys: new Set<string>(), evaluations: [] };
    for (const connector of firstArray(row, 'connectorIds', 'ConnectorIds')) {
      const value = String(connector ?? '').trim();
      if (value) application.connectorKeys.add(value);
    }
    const singleConnector = firstText(row, 'connectorId', 'ConnectorId', 'connectorPublicId', 'ConnectorPublicId');
    if (singleConnector) application.connectorKeys.add(singleConnector);
    if (evaluation) application.evaluations.push(evaluation);
    platform.applications.set(applicationKey, application);
    platforms.set(platformKey, platform);
  };

  technicalScopeApplications.forEach(value => register(asRecord(value)));
  evaluations.forEach((row, index) => register(row, {
    key: firstText(row, 'canonicalKey', 'CanonicalKey') || `evaluation:${index}`,
    row,
    outcome: evaluationOutcome(firstText(row, 'accessComparisonResult', 'AccessComparisonResult')),
  }));
  return platforms;
}

function personContext(value: unknown): PersonContext | null {
  const result = asRecord(value);
  const source = asRecord(firstValue(result, 'person', 'Person'));
  const id = validEntityId(firstText(source, 'personPublicId', 'PersonPublicId', 'id', 'Id'));
  if (!id) return null;
  return {
    id,
    name: firstText(source, 'personName', 'PersonName') || 'Identidad sin nombre',
    employeeNumber: firstText(source, 'employeeNumber', 'EmployeeNumber'),
    source,
  };
}

function evaluationMatchesPerson(row: AnyRecord, person: PersonContext) {
  const personId = validEntityId(firstText(row, 'personPublicId', 'PersonPublicId', 'id', 'Id'));
  if (personId) return personId === person.id;
  const employeeNumber = firstText(row, 'employeeNumber', 'EmployeeNumber');
  if (employeeNumber && person.employeeNumber) return normalizeKey(employeeNumber) === normalizeKey(person.employeeNumber);
  const personName = firstText(row, 'personName', 'PersonName');
  return Boolean(personName && normalizeKey(personName) === normalizeKey(person.name));
}

function placementsFor(person: AnyRecord): PlacementSegment[][] {
  const assignments = firstArray(person, 'formalAssignments', 'FormalAssignments').map(asRecord);
  const laborRoles = firstArray(person, 'laborRoles', 'LaborRoles').map(asRecord);
  const placements: PlacementSegment[][] = [];
  for (const assignment of assignments) {
    const positionCode = firstText(assignment, 'positionCode', 'PositionCode');
    const positionName = firstText(assignment, 'positionName', 'PositionName') || positionCode || 'Sin posición';
    const path = firstArray(assignment, 'organizationPath', 'OrganizationPath').map((value, index) => {
      const unit = asRecord(value);
      const code = firstText(unit, 'code', 'Code');
      const name = firstText(unit, 'name', 'Name') || code || 'Unidad sin nombre';
      return { key: `organization:${normalizeKey(code || name)}:${index}`, type: 'OrganizationUnit' as const, code, name };
    });
    if (path.length === 0) path.push({ key: 'organization:unassigned:0', type: 'OrganizationUnit', code: '', name: 'Sin unidad organizativa' });
    const matchingRoles = laborRoles.filter(role => firstArray(role, 'origins', 'Origins').some(value => {
      const origin = asRecord(value);
      return firstText(origin, 'type', 'Type').toLowerCase() === 'position'
        && normalizeKey(firstText(origin, 'sourceName', 'SourceName')) === normalizeKey(positionName);
    }));
    const roles = matchingRoles.length > 0 ? matchingRoles : [null];
    for (const role of roles) {
      const roleCode = role ? firstText(role, 'code', 'Code') : '';
      const roleName = role ? firstText(role, 'name', 'Name') || roleCode : 'Sin rol laboral';
      placements.push([
        ...path,
        { key: `position:${normalizeKey(positionCode || positionName)}`, type: 'Position', code: positionCode, name: positionName },
        { key: `laborrole:${normalizeKey(roleCode || roleName)}`, type: 'LaborRole', code: roleCode, name: roleName },
      ]);
    }
  }
  if (placements.length === 0) {
    placements.push([
      { key: 'organization:unassigned:0', type: 'OrganizationUnit', code: '', name: 'Sin unidad organizativa' },
      { key: 'position:unassigned', type: 'Position', code: '', name: 'Sin posición' },
      { key: 'laborrole:unassigned', type: 'LaborRole', code: '', name: 'Sin rol laboral' },
    ]);
  }
  return placements;
}

function getOrAddNode(
  nodes: Map<string, MutableHierarchyNode>,
  value: Omit<CertificationHierarchyNode, 'statistics' | 'children' | 'isAdditionalLaborRoleGroup'> & { isAdditionalLaborRoleGroup?: boolean },
) {
  const existing = nodes.get(value.key);
  if (existing) return existing;
  const created: MutableHierarchyNode = {
    ...value,
    isAdditionalLaborRoleGroup: value.isAdditionalLaborRoleGroup ?? false,
    children: new Map(),
    personStates: new Map(),
    accessOutcomes: new Map(),
  };
  nodes.set(value.key, created);
  return created;
}

function observe(node: MutableHierarchyNode, personId: EntityId, state: CertificationHierarchyPersonState, evaluations: EvaluationEntry[]) {
  const current = node.personStates.get(personId);
  node.personStates.set(personId, strongestState(current, state));
  evaluations.filter(entry => ['TechnicalRole', 'TechnicalPermission'].includes(firstText(entry.row, 'accessKind', 'AccessKind')))
    .forEach(entry => node.accessOutcomes.set(entry.key, entry.outcome));
}

function strongestState(left: CertificationHierarchyPersonState | undefined, right: CertificationHierarchyPersonState) {
  const weight = { noApplicable: 0, ok: 1, deviation: 2, incomplete: 3 } as const;
  return !left || weight[right] > weight[left] ? right : left;
}

function finalizeNode(node: MutableHierarchyNode): CertificationHierarchyNode {
  const states = [...node.personStates.values()];
  const outcomes = [...node.accessOutcomes.values()];
  const people = states.length;
  const ok = states.filter(state => state === 'ok' || state === 'noApplicable').length;
  const deviation = states.filter(state => state === 'deviation').length;
  const coverageIncomplete = states.filter(state => state === 'incomplete').length;
  const noApplicableAccess = states.filter(state => state === 'noApplicable').length;
  const percentage = (value: number) => people > 0 ? Math.round((value * 10000) / people) / 100 : 0;
  return {
    key: node.key,
    type: node.type,
    code: node.code,
    name: node.name,
    isAdditionalLaborRoleGroup: node.isAdditionalLaborRoleGroup,
    statistics: {
      people,
      ok,
      deviation,
      coverageIncomplete,
      okPercentage: percentage(ok),
      deviationPercentage: percentage(deviation),
      coverageIncompletePercentage: percentage(coverageIncomplete),
      noApplicableAccess,
      noApplicableAccessPercentage: percentage(noApplicableAccess),
      accesses: outcomes.filter(outcome => outcome !== 'neutral').length,
      evaluatedAccesses: outcomes.filter(outcome => outcome === 'compliant' || outcome === 'finding').length,
      compliantAccesses: outcomes.filter(outcome => outcome === 'compliant').length,
      findings: outcomes.filter(outcome => outcome === 'finding').length,
      notEvaluableAccesses: outcomes.filter(outcome => outcome === 'notEvaluable').length,
    },
    children: [...node.children.values()].map(finalizeNode).sort(compareNodes),
    person: node.person,
  };
}

function collectPersonRoutes(
  nodes: CertificationHierarchyNode[],
  ancestors: CertificationHierarchyNode[],
  query: string,
  routes: CertificationHierarchyPersonRoute[],
) {
  for (const node of nodes) {
    const path = [...ancestors, node];
    if (node.type === 'Person' && node.person) {
      const nameParts = node.name.split(/\s+/).filter(Boolean);
      const personNameMatches = nameParts.some((_, split) => {
        const candidate = split === 0
          ? node.name
          : [...nameParts.slice(split), ...nameParts.slice(0, split)].join(' ');
        return normalizeKey(candidate).includes(query);
      });
      const otherFieldsMatch = normalizeKey([node.person.employeeNumber, ...node.person.accounts].join(' ')).includes(query);
      if (personNameMatches || otherFieldsMatch) {
        routes.push({
          routeKey: path.map(segment => segment.key).join('/'),
          personPublicId: node.person.id,
          personName: node.name,
          employeeNumber: node.person.employeeNumber,
          accounts: node.person.accounts,
          state: node.person.state,
          path: path.map(toRemoteNode),
        });
      }
    }
    collectPersonRoutes(node.children, path, query, routes);
  }
}

function toRemoteNode(node: CertificationHierarchyNode): CertificationHierarchyRemoteNode {
  const { children, ...view } = node;
  return { ...view, hasChildren: children.length > 0 };
}

function stateFor(entries: EvaluationEntry[]): CertificationHierarchyPersonState {
  if (entries.some(entry => entry.outcome === 'notEvaluable'
    || firstText(entry.row, 'evaluationReasonCode', 'EvaluationReasonCode') === 'ExternalAccountAbsent')) return 'incomplete';
  if (entries.some(entry => entry.outcome === 'finding')) return 'deviation';
  return entries.some(entry => entry.outcome === 'compliant' && ['TechnicalRole', 'TechnicalPermission'].includes(firstText(entry.row, 'accessKind', 'AccessKind'))) ? 'ok' : 'noApplicable';
}

function evaluationOutcome(value: string): EvaluationOutcome {
  const normalized = value.toLowerCase();
  if (normalized === 'compliant') return 'compliant';
  if (normalized === 'notapplicable') return 'neutral';
  if (normalized === 'notevaluable' || !normalized) return 'notEvaluable';
  return ['missing', 'excess', 'forbidden', 'orphan', 'unmapped'].includes(normalized) ? 'finding' : 'notEvaluable';
}

function compareNodes(left: CertificationHierarchyNode, right: CertificationHierarchyNode) {
  return hierarchyCollator.compare(left.name, right.name) || hierarchyCollator.compare(left.code, right.code);
}

function entityKey(prefix: string, row: AnyRecord, idFields: string[], code: string, name: string) {
  const id = validEntityId(firstText(row, ...idFields));
  return `${prefix}:${id ?? normalizeKey(code || name)}`;
}

function validEntityId(value: string): EntityId | null {
  if (!value) return null;
  return value as EntityId;
}

function normalizeKey(value: string) {
  return normalizeSearchText(value);
}

function asRecord(value: unknown): AnyRecord {
  return value && typeof value === 'object' && !Array.isArray(value) ? value as AnyRecord : {};
}

function firstValue(row: AnyRecord, ...names: string[]) {
  for (const name of names) if (row[name] !== undefined && row[name] !== null) return row[name];
  return undefined;
}

function firstText(row: AnyRecord, ...names: string[]) {
  const value = firstValue(row, ...names);
  return value === undefined ? '' : String(value).trim();
}

function firstArray(row: AnyRecord, ...names: string[]): unknown[] {
  const value = firstValue(row, ...names);
  return Array.isArray(value) ? value : [];
}
