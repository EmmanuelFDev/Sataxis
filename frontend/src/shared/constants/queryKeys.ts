/**
 * Registro centralizado y canónico de Consultas, Claves e Intervalos de Frescura por Entidad de Dominio en SATAxis.
 *
 * Estándar jerárquico estricto por entidad:
 * - `all`:        ['[entidad]']
 * - `options`:    ['[entidad]', 'options']
 * - `detail`:     (id) => ['[entidad]', String(id)]
 * - `governance`: ['[entidad]', 'governance'] (si aplica)
 * - `tree`:       ['[entidad]', 'tree'] (si aplica)
 */

import type { EntityId } from '../entityId';

export const STALE_TIMES = {
  /** 0ms: Para frescura inmediata en cada navegación, evitando bugs de datos viejos o stale IDs desfasados */
  live: 0,

  short: 60_000,
  /** 15s: Para entidades de edición frecuente donde se desea frescura casi inmediata */
  dynamic: 15_000,
  /** 2 min: Preset estándar para grillas y listados principales */
  standard: 120_000,
  /** 5 min: Preset extendido para datos estables */
  extended: 300_000,
  /** 15 min: Para catálogos estáticos que raramente cambian */
  static: 900_000,
} as const;

export const GC_TIMES = {
  /** 0ms: Sin persistencia en caché al desmontar */
  none: 0,
  /** 5 min en memoria de garbage collection */
  short: 300_000,
  /** 15 min estándar en memoria de caché */
  standard: 900_000,
  /** 30 min extendido */
  extended: 1_800_000,
} as const;

/** Recuperación de catálogos remotos, sin polling ni cambios en la política de las tablas. */
export const SELECTOR_REFRESH_OPTIONS = {
  // Mostrar la caché sin bloquear y recuperar opciones al abrir, volver o reconectar.
  staleTime: STALE_TIMES.short,
  refetchOnMount: 'always',
  refetchOnWindowFocus: 'always',
  refetchOnReconnect: 'always',
} as const;

/**
 * ─── PRESETS CANÓNICOS DE QUERY (CACHÉ Y FRESCURA) ────────────────────────
 * Presets listos para usar según el tipo de componente.
 */
export const QUERY_PRESETS = {
  /**
   * ⚡ SELECTORES Y MODALES (Recomendado para PersonSelect, OrgDualListSelector, etc.):
   * - Al reabrir: Carga instantánea (0ms) desde la memoria sin spinners.
   * - Frescura: 1 minuto. Persistencia en memoria: 5 minutos.
   */
  instantSelector: {
    staleTime: STALE_TIMES.short,
    gcTime: GC_TIMES.short,
  },

  /** Catálogos remotos: caché inmediata y recuperación al reabrir, volver o reconectar. */
  remoteSelector: {
    ...SELECTOR_REFRESH_OPTIONS,
    gcTime: GC_TIMES.short,
  },

  /**
   * 📊 GRILLAS Y TABLAS PRINCIPALES (Recomendado para DataGrid y listados principales):
   * - Al entrar: Muestra la data anterior al instante en 0ms (gracias a gcTime) y pide data fresca en background (staleTime 0ms).
   * - Frescura: Inmediata (0ms). Persistencia en memoria: 15 minutos.
   */
  standardGrid: {
    staleTime: STALE_TIMES.standard,
    gcTime: GC_TIMES.standard,
  },

  /**
   * 🔄 TIEMPO REAL / AUDITORÍA (Recomendado para Logs de Workers o estados críticos):
   * - Siempre consulta datos frescos al backend en cada navegación.
   * - Frescura: 0ms. Persistencia: 0ms.
   */
  realtime: {
    staleTime: STALE_TIMES.live,
    gcTime: GC_TIMES.none,
  },

  /**
   * 🗂️ CATÁLOGOS ESTÁTICOS (Recomendado para Catálogos que casi nunca cambian):
   * - Se descarga 1 sola vez y se conserva en memoria.
   * - Frescura: 5 minutos. Persistencia en memoria: 15 minutos.
   */
  staticCatalog: {
    staleTime: STALE_TIMES.extended, // 5 min
    gcTime: GC_TIMES.standard,       // 15 min
  },
} as const;


/** Registro centralizado de Consultas, Claves y Presets por Entidad de Dominio */
export const DOMAIN_QUERIES = {
  enterpriseLookups: {
    keys: {
      domain: ['enterprise-lookups'] as const,
      table: ['enterprise-lookups', 'table'] as const,
      list: ['enterprise-lookups', 'list'] as const,
      select: ['enterprise-lookups', 'select'] as const,
      item: (kind: string, id: EntityId) => ['enterprise-lookups', 'item', kind, id] as const,
    },
    table: QUERY_PRESETS.standardGrid,
    list: QUERY_PRESETS.remoteSelector,
    select: QUERY_PRESETS.remoteSelector,
    item: QUERY_PRESETS.standardGrid,
  },
  notifications: {
    keys: {
      domain: ['notifications'] as const,
      table: ['notifications', 'table'] as const,
      list: ['notifications', 'list'] as const,
      select: ['notifications', 'select'] as const,
      item: (id: string) => ['notifications', 'item', id] as const,
      summary: ['notifications', 'summary'] as const,
      operationResults: ['notifications', 'select', 'operationResults'] as const,
    },
    table: QUERY_PRESETS.realtime,
    list: { ...QUERY_PRESETS.realtime, ...SELECTOR_REFRESH_OPTIONS },
    select: { ...QUERY_PRESETS.realtime, ...SELECTOR_REFRESH_OPTIONS },
    // El detalle puede revalidarse al recuperar foco, pero debe conservar la
    // última respuesta para que las acciones expandidas no se desmonten ni
    // vuelvan a su carga inicial durante un refetch o remonte breve.
    item: { ...QUERY_PRESETS.realtime, gcTime: GC_TIMES.short },
  },
  approvers: {
    keys: {
      domain: ['approvers'] as const,
      table: ['approvers', 'table'] as const,
      list: ['approvers', 'list'] as const,
      select: ['approvers', 'select'] as const,
      item: (id: string) => ['approvers', 'item', id] as const,
    },
    table: QUERY_PRESETS.standardGrid, list: QUERY_PRESETS.remoteSelector, select: QUERY_PRESETS.remoteSelector, item: QUERY_PRESETS.standardGrid,
  },
  testDataSets: {
    keys: {
      domain: ['testDataSets'] as const,
      table: ['testDataSets', 'table'] as const,
      list: ['testDataSets', 'list'] as const,
      select: ['testDataSets', 'select'] as const,
      item: (identifier: string) => ['testDataSets', 'item', identifier] as const,
    },
    table: QUERY_PRESETS.standardGrid,
    list: QUERY_PRESETS.remoteSelector,
    select: QUERY_PRESETS.remoteSelector,
    item: QUERY_PRESETS.standardGrid,
  },
  accessDeviations: {
    keys: {
      domain: ['access-deviations'] as const,
      table: ['access-deviations', 'table'] as const,
      list: ['access-deviations', 'list'] as const,
      select: ['access-deviations', 'select'] as const,
      item: (id: string) => ['access-deviations', 'item', id] as const,
    },
    table: QUERY_PRESETS.realtime, list: QUERY_PRESETS.remoteSelector, select: QUERY_PRESETS.remoteSelector, item: QUERY_PRESETS.realtime,
  },
  accountDiscoveryExecutions: {
    keys: {
      domain: ['account-discovery-executions'] as const,
      table: ['account-discovery-executions', 'table'] as const,
      list: ['account-discovery-executions', 'list'] as const,
      select: ['account-discovery-executions', 'select'] as const,
      item: (runId: string) => ['account-discovery-executions', 'item', runId] as const,
    },
    table: QUERY_PRESETS.realtime, list: QUERY_PRESETS.remoteSelector, select: QUERY_PRESETS.remoteSelector, item: QUERY_PRESETS.realtime,
  },
  accountDiscoveryObservations: {
    keys: {
      domain: ['account-discovery-observations'] as const,
      table: ['account-discovery-observations', 'table'] as const,
      list: ['account-discovery-observations', 'list'] as const,
      select: ['account-discovery-observations', 'select'] as const,
      item: (id: string) => ['account-discovery-observations', 'item', id] as const,
    },
    table: QUERY_PRESETS.realtime, list: QUERY_PRESETS.remoteSelector, select: QUERY_PRESETS.remoteSelector, item: QUERY_PRESETS.realtime,
  },
  accountPolicies: {
    keys: {
      domain: ['account-policies'] as const,
      item: (id: string) => ['account-policies', 'item', id] as const,
    },
    item: QUERY_PRESETS.realtime,
  },
  governedResourceStates: {
    keys: {
      domain: ['governed-resource-states'] as const,
      item: (entityType: string, entityId: EntityId) =>
        ['governed-resource-states', entityType, entityId] as const,
    },
    item: {
      staleTime: STALE_TIMES.live,
      gcTime: GC_TIMES.short,
    },
  },
  technicalConnections: {
    keys: {
      domain: ['technical-connections'] as const,
      table: ['technical-connections', 'table'] as const,
      list: ['technical-connections', 'list'] as const,
      select: ['technical-connections', 'select'] as const,
      item: (id: EntityId) => ['technical-connections', 'item', id] as const,
      governedStates: ['technical-connections', 'governed-states'] as const,
    },
    table: QUERY_PRESETS.standardGrid,
    list: QUERY_PRESETS.remoteSelector,
    select: QUERY_PRESETS.remoteSelector,
    item: QUERY_PRESETS.standardGrid,
  },
  technicalRoles: {
    keys: {
      domain: ['technical-roles'] as const,
      organizationScopeTable: ['technical-roles', 'table', 'organization-scope'] as const,
      table: ['technical-roles', 'table'] as const,
      list: ['technical-roles', 'list'] as const,
      select: ['technical-roles', 'select'] as const,
      item: (id: EntityId) => ['technical-roles', 'item', id] as const,
    },
    table: QUERY_PRESETS.standardGrid,
    list: QUERY_PRESETS.remoteSelector,
    select: QUERY_PRESETS.remoteSelector,
    item: QUERY_PRESETS.standardGrid,
  },
  technicalPermissions: {
    keys: {
      domain: ['technical-permissions'] as const,
      organizationScopeTable: ['technical-permissions', 'table', 'organization-scope'] as const,
      table: ['technical-permissions', 'table'] as const,
      list: ['technical-permissions', 'list'] as const,
      select: ['technical-permissions', 'select'] as const,
      item: (id: EntityId) => ['technical-permissions', 'item', id] as const,
    },
    table: QUERY_PRESETS.standardGrid,
    list: QUERY_PRESETS.remoteSelector,
    select: QUERY_PRESETS.remoteSelector,
    item: QUERY_PRESETS.standardGrid,
  },
  technicalAccessResources: {
    keys: {
      domain: ['technical-access-resources'] as const,
      table: ['technical-access-resources', 'table'] as const,
      list: ['technical-access-resources', 'list'] as const,
      select: ['technical-access-resources', 'select'] as const,
      item: (id: EntityId) => ['technical-access-resources', 'item', id] as const,
    },
    table: QUERY_PRESETS.standardGrid,
    list: QUERY_PRESETS.remoteSelector,
    select: QUERY_PRESETS.remoteSelector,
    item: QUERY_PRESETS.standardGrid,
  },
  companies: {
    keys: {
      domain: ['companies'], table: ['companies', 'table'], list: ['companies', 'list'],
      select: ['companies', 'select'], item: (id: EntityId) => ['companies', String(id)],
    },
    table: QUERY_PRESETS.standardGrid, list: QUERY_PRESETS.remoteSelector,
    select: QUERY_PRESETS.remoteSelector, item: QUERY_PRESETS.standardGrid,
  },
  businessApplications: {
    keys: {
      domain: ['applications'], table: ['applications', 'table'], list: ['applications', 'list'],
      select: ['applications', 'select'], item: (id: EntityId) => ['applications', String(id)],
      governedStates: ['applications', 'governedStates'] as const,
      governedDetail: (id: EntityId, scope: string) => ['applications', 'governedDetail', String(id), scope] as const,
    },
    table: QUERY_PRESETS.standardGrid, list: QUERY_PRESETS.remoteSelector,
    select: QUERY_PRESETS.remoteSelector, item: QUERY_PRESETS.standardGrid,
  },
  certificationCampaignRuns: {
    keys: {
      domain: ['certificationCampaignRuns'] as const,
      table: ['certificationCampaignRuns', 'table'] as const,
      list: ['certificationCampaignRuns', 'list'] as const,
      select: ['certificationCampaignRuns', 'select'] as const,
      item: (id: EntityId) => ['certificationCampaignRuns', 'item', id] as const,
      liveItem: (id: EntityId) => ['certificationCampaignRuns', 'item', id, 'live'] as const,
      progress: (id: EntityId) => ['certificationCampaignRuns', 'item', id, 'progress'] as const,
      header: (id: EntityId) => ['certificationCampaignRuns', 'item', id, 'header'] as const,
      statusMap: (id: EntityId, page: number) => ['certificationCampaignRuns', 'item', id, 'statusMap', page] as const,
      personAccesses: (id: EntityId, person: EntityId, node: string, query: { page: number; pageSize: number; search: string;
        resultFilter: string; sortBy: string; sortDir: string }) =>
        ['certificationCampaignRuns', 'item', id, 'person', person, node, 'accesses', query] as const,
      personFindings: (id: EntityId, person: EntityId, node: string, query: { page: number; pageSize: number; search: string;
        category: string; criticality: string; applicationId?: EntityId; status: string; grouping: string; sortBy: string; sortDir: string }) =>
        ['certificationCampaignRuns', 'item', id, 'person', person, node, 'findings', query] as const,
      personIncidents: (id: EntityId, person: EntityId, node: string, query: { page: number; pageSize: number; search: string;
        severity: string; sortBy: string; sortDir: string; selectedIncidentId: string }) =>
        ['certificationCampaignRuns', 'item', id, 'person', person, node, 'incidents', query] as const,
      incidentGroups: (id: EntityId, page: number, pageSize: number, sortBy: string, sortDir: string) =>
        ['certificationCampaignRuns', 'item', id, 'incidentGroups', page, pageSize, sortBy, sortDir] as const,
      findings: (id: EntityId, query: { page: number; pageSize: number; search: string; category: string; criticality: string;
        applicationId?: EntityId; status: string; grouping: string; sortBy: string; sortDir: string }) =>
        ['certificationCampaignRuns', 'item', id, 'findings', query] as const,
      incidents: (id: EntityId, query: { page: number; pageSize: number; search: string; reason: string; accessFilter: string; sortBy: string; sortDir: string }) =>
        ['certificationCampaignRuns', 'item', id, 'incidents', query] as const,
      incidentAccesses: (id: EntityId, root: EntityId, incident: string, query: { page: number; pageSize: number; search: string; resultFilter: string; sortBy: string; sortDir: string }) =>
        ['certificationCampaignRuns', 'item', id, 'incidentAccesses', root, incident, query] as const,
      incidentDeviations: (id: EntityId, root: EntityId, incident: string, page: number, pageSize: number) =>
        ['certificationCampaignRuns', 'item', id, 'incidentDeviations', root, incident, page, pageSize] as const,
      coverage: (id: EntityId, query: { dimension: string; page: number; pageSize: number; search: string; sortBy: string; sortDir: string }) =>
        ['certificationCampaignRuns', 'item', id, 'coverage', query] as const,
      evaluation: (id: EntityId, itemId: string) => ['certificationCampaignRuns', 'item', id, 'evaluation', itemId] as const,
      events: (id: EntityId, page: number, pageSize: number) => ['certificationCampaignRuns', 'item', id, 'events', page, pageSize] as const,
      pdfExport: (id: EntityId, requestId: string) => ['certificationCampaignRuns', 'item', id, 'pdfExport', requestId] as const,
      unclassifiedAccesses: (id: EntityId, connectorId: EntityId, page: number, pageSize: number, personId = '', nodeKey = '') =>
        ['certificationCampaignRuns', 'item', id, 'unclassifiedAccesses', connectorId, page, pageSize, personId, nodeKey] as const,
    },
    table: QUERY_PRESETS.realtime,
    list: QUERY_PRESETS.remoteSelector,
    select: QUERY_PRESETS.remoteSelector,
    item: QUERY_PRESETS.realtime,
    unclassifiedAccesses: QUERY_PRESETS.standardGrid,
  },
  sodRules: {
      keys: {
        domain: ['sodrules'] as const,
        table: ['sodrules', 'table'] as const,
        list: ['sodrules', 'list'] as const,
        select: ['sodrules', 'select'] as const,
        item: (id: EntityId) => ['sodrules', 'item', id] as const,
        governedStates: ['sodrules', 'governed-states'] as const,
      },
    table: QUERY_PRESETS.standardGrid,
    list: QUERY_PRESETS.remoteSelector,
    select: QUERY_PRESETS.remoteSelector,
    item: QUERY_PRESETS.standardGrid,
  },
  accounts: {
    keys: {
      domain: ['accounts'] as const,
      table: ['accounts', 'table'] as const,
      organizationScopeTable: ['accounts', 'table', 'organization-scope'] as const,
      list: ['accounts', 'list'] as const,
      synchronizationList: (personId: EntityId | null) => ['accounts', 'list', 'synchronization', personId] as const,
      select: ['accounts', 'select'] as const,
      item: (id: EntityId) => ['accounts', 'item', id] as const,
      viewDetail: (id: EntityId) => ['accounts', 'item', id, 'view-detail'] as const,
      governedStates: (ids: readonly EntityId[]) => ['accounts', 'governed-states', ...ids] as const,
      governedDetail: (id: EntityId) => ['accounts', 'governed-detail', id] as const,
      personGovernedDetails: (personId: EntityId) => ['accounts', 'person-governed-details', personId] as const,
    },
    table: QUERY_PRESETS.standardGrid,
    list: QUERY_PRESETS.remoteSelector,
    select: QUERY_PRESETS.remoteSelector,
    item: QUERY_PRESETS.standardGrid,
  },
  accessGovernancePolicies: {
    keys: {
      domain: ['accessgovernancepolicies'] as const,
      table: ['accessgovernancepolicies', 'table'] as const,
      list: ['accessgovernancepolicies', 'list'] as const,
      select: ['accessgovernancepolicies', 'select'] as const,
      item: (id: EntityId) => ['accessgovernancepolicies', 'item', id] as const,
    },
    table: QUERY_PRESETS.standardGrid,
    list: QUERY_PRESETS.remoteSelector,
    select: QUERY_PRESETS.remoteSelector,
    item: QUERY_PRESETS.standardGrid,
  },
  actionGovernancePolicies: {
    keys: {
      domain: ['actiongovernancepolicies'] as const,
      table: ['actiongovernancepolicies', 'table'] as const,
      list: ['actiongovernancepolicies', 'list'] as const,
      item: (id: EntityId) => ['actiongovernancepolicies', 'item', id] as const,
    },
    table: QUERY_PRESETS.standardGrid,
    list: QUERY_PRESETS.remoteSelector,
    item: QUERY_PRESETS.standardGrid,
  },
  sysRoles: {
    keys: {
      domain: ['sysRoles'] as const,
      table: ['sysRoles', 'table'] as const,
      list: ['sysRoles', 'list'] as const,
      select: ['sysRoles', 'select'] as const,
      item: (id: EntityId) => ['sysRoles', 'item', id] as const,
    },
    table: QUERY_PRESETS.standardGrid,
    list: { ...QUERY_PRESETS.standardGrid, ...SELECTOR_REFRESH_OPTIONS },
    select: QUERY_PRESETS.remoteSelector,
    item: QUERY_PRESETS.standardGrid,
  },
  sysGroups: {
    keys: {
      domain: ['sysGroups'] as const,
      table: ['sysGroups', 'table'] as const,
      list: ['sysGroups', 'list'] as const,
      select: ['sysGroups', 'select'] as const,
      item: (id: EntityId) => ['sysGroups', 'item', id] as const,
    },
    table: QUERY_PRESETS.standardGrid,
    list: { ...QUERY_PRESETS.standardGrid, ...SELECTOR_REFRESH_OPTIONS },
    select: QUERY_PRESETS.remoteSelector,
    item: QUERY_PRESETS.standardGrid,
  },
  sysUsers: {
    keys: {
      domain: ['sysUsers'] as const,
      table: ['sysUsers', 'table'] as const,
      list: ['sysUsers', 'list'] as const,
      select: ['sysUsers', 'select'] as const,
      item: (id: EntityId) => ['sysUsers', 'item', id] as const,
    },
    table: QUERY_PRESETS.standardGrid,
    list: { ...QUERY_PRESETS.standardGrid, ...SELECTOR_REFRESH_OPTIONS },
    select: QUERY_PRESETS.remoteSelector,
    item: QUERY_PRESETS.standardGrid,
  },
  scheduledJobs: {
    keys: {
      domain: ['scheduled-jobs'] as const,
      table: ['scheduled-jobs', 'table'] as const,
      list: ['scheduled-jobs', 'list'] as const,
      select: ['scheduled-jobs', 'select'] as const,
      queue: ['scheduled-jobs', 'queue'] as const,
      item: (id: EntityId) => ['scheduled-jobs', 'item', id] as const,
    },
    table: QUERY_PRESETS.realtime,
    list: { ...QUERY_PRESETS.realtime, ...SELECTOR_REFRESH_OPTIONS },
    select: { ...QUERY_PRESETS.realtime, ...SELECTOR_REFRESH_OPTIONS },
    item: QUERY_PRESETS.realtime,
  },
  scheduledJobRuns: {
    keys: {
      domain: ['scheduledJobRuns'] as const,
      table: ['scheduledJobRuns', 'table'] as const,
      list: ['scheduledJobRuns', 'list'] as const,
      select: ['scheduledJobRuns', 'select'] as const,
      item: (id: EntityId) => ['scheduledJobRuns', 'item', id] as const,
    },
    table: QUERY_PRESETS.realtime,
    list: { ...QUERY_PRESETS.realtime, ...SELECTOR_REFRESH_OPTIONS },
    select: { ...QUERY_PRESETS.realtime, ...SELECTOR_REFRESH_OPTIONS },
    item: QUERY_PRESETS.realtime,
  },
  workerControlCommands: {
    keys: {
      domain: ['execution-queue', 'commands'] as const,
      table: ['execution-queue', 'commands', 'table'] as const,
      list: ['execution-queue', 'commands', 'list'] as const,
      select: ['execution-queue', 'commands', 'select'] as const,
      item: (id: EntityId) => ['execution-queue', 'commands', 'item', id] as const,
    },
    table: QUERY_PRESETS.instantSelector,
    list: QUERY_PRESETS.remoteSelector,
    select: QUERY_PRESETS.remoteSelector,
    item: QUERY_PRESETS.instantSelector,
  },
  accessPolicyExceptions: {
    keys: {
      domain: ['accessPolicyExceptions'] as const,
      table: ['accessPolicyExceptions', 'table'] as const,
      list: ['accessPolicyExceptions', 'list'] as const,
      select: ['accessPolicyExceptions', 'select'] as const,
      item: (id: EntityId) => ['accessPolicyExceptions', 'item', id] as const,
    },
    table: QUERY_PRESETS.standardGrid,
    list: QUERY_PRESETS.remoteSelector,
    select: QUERY_PRESETS.remoteSelector,
    item: QUERY_PRESETS.standardGrid,
  },
  reportRuns: {
    keys: {
      domain: ['reportRuns'] as const,
      table: ['reportRuns', 'table'] as const,
      list: ['reportRuns', 'list'] as const,
      select: ['reportRuns', 'select'] as const,
      item: (id: EntityId) => ['reportRuns', 'item', id] as const,
    },
    table: QUERY_PRESETS.realtime,
    list: QUERY_PRESETS.remoteSelector,
    select: QUERY_PRESETS.remoteSelector,
    item: QUERY_PRESETS.realtime,
  },
  reportDefinitions: {
    keys: {
      domain: ['reportDefinitions'] as const,
      table: ['reportDefinitions', 'table'] as const,
      metadata: (codes: readonly string[]) => ['reportDefinitions', 'table', 'metadata', codes] as const,
      list: ['reportDefinitions', 'list'] as const,
      select: ['reportDefinitions', 'select'] as const,
      filterOptions: (reportCode: string, filter: string) => ['reportDefinitions', 'filter-options', reportCode, filter] as const,
      item: (id: EntityId) => ['reportDefinitions', 'item', id] as const,
    },
    table: QUERY_PRESETS.realtime,
    list: { ...QUERY_PRESETS.realtime, ...SELECTOR_REFRESH_OPTIONS },
    select: QUERY_PRESETS.remoteSelector,
    item: QUERY_PRESETS.realtime,
  },
  connectorRuns: {
    keys: {
      domain: ['connectorRuns'] as const,
      table: ['connectorRuns', 'table'] as const,
      list: ['connectorRuns', 'list'] as const,
      select: ['connectorRuns', 'select'] as const,
      item: (id: EntityId) => ['connectorRuns', 'item', id] as const,
    },
    table: QUERY_PRESETS.realtime,
    list: QUERY_PRESETS.remoteSelector,
    select: QUERY_PRESETS.remoteSelector,
    item: QUERY_PRESETS.realtime,
  },
  connectorRunLogs: {
    keys: {
      domain: ['connectorRunLogs'] as const,
      table: ['connectorRunLogs', 'table'] as const,
      list: ['connectorRunLogs', 'list'] as const,
      select: ['connectorRunLogs', 'select'] as const,
      item: (id: EntityId) => ['connectorRunLogs', 'item', id] as const,
    },
    table: QUERY_PRESETS.realtime,
    list: QUERY_PRESETS.remoteSelector,
    select: QUERY_PRESETS.remoteSelector,
    item: QUERY_PRESETS.realtime,
  },
  connectorRunWarnings: {
    keys: {
      domain: ['connectorRunWarnings'] as const,
      table: ['connectorRunWarnings', 'table'] as const,
      list: ['connectorRunWarnings', 'list'] as const,
      select: ['connectorRunWarnings', 'select'] as const,
      item: (id: EntityId) => ['connectorRunWarnings', 'item', id] as const,
    },
    table: QUERY_PRESETS.realtime,
    list: QUERY_PRESETS.remoteSelector,
    select: QUERY_PRESETS.remoteSelector,
    item: QUERY_PRESETS.realtime,
  },
  agileRoles: {
    keys: {
      domain: ['agileGovernance-agile-roles'] as const,
      table: ['agileGovernance-agile-roles', 'table'] as const,
      list: ['agileGovernance-agile-roles', 'list'] as const,
      select: ['agileGovernance-agile-roles', 'select'] as const,
      item: (id: EntityId) => ['agileGovernance-agile-roles', 'item', id] as const,
    },
    table: QUERY_PRESETS.standardGrid,
    list: QUERY_PRESETS.remoteSelector,
    select: QUERY_PRESETS.remoteSelector,
    item: QUERY_PRESETS.standardGrid,
  },
  agileRoleConfigurations: {
    keys: {
      domain: ['agileGovernance-structureroleconfigurations'] as const,
      table: ['agileGovernance-structureroleconfigurations', 'table'] as const,
      list: ['agileGovernance-structureroleconfigurations', 'list'] as const,
      select: ['agileGovernance-structureroleconfigurations', 'select'] as const,
      item: (id: EntityId) => ['agileGovernance-structureroleconfigurations', 'item', id] as const,
    },
    table: QUERY_PRESETS.standardGrid,
    list: QUERY_PRESETS.remoteSelector,
    select: QUERY_PRESETS.remoteSelector,
    item: QUERY_PRESETS.standardGrid,
  },
  personAgileRoleAssignments: {
    keys: {
      domain: ['agileGovernance-person-agile-role-assignments'] as const,
      table: ['agileGovernance-person-agile-role-assignments', 'table'] as const,
      organizationScopeTable: ['agileGovernance-person-agile-role-assignments', 'table', 'organization-scope'] as const,
      list: ['agileGovernance-person-agile-role-assignments', 'list'] as const,
      select: ['agileGovernance-person-agile-role-assignments', 'select'] as const,
      item: (id: EntityId) => ['agileGovernance-person-agile-role-assignments', 'item', id] as const,
      byPerson: (personId: EntityId) => ['agileGovernance-person-agile-role-assignments', 'by-person', String(personId)] as const,
      byStructure: (structureType: string, structureId: EntityId, search = '') => ['agileGovernance-person-agile-role-assignments', 'by-structure', structureType, String(structureId), search] as const,
      byAgileRole: (agileRoleId: EntityId, search = '') => ['agileGovernance-person-agile-role-assignments', 'by-agile-role', String(agileRoleId), search] as const,
      validityPreview: (structureType: string, structureId: EntityId, agileRoleId: EntityId, validFrom: string, validTo: string) =>
        ['agileGovernance-person-agile-role-assignments', 'validity-preview', structureType, structureId, agileRoleId, validFrom, validTo] as const,
    },
    table: QUERY_PRESETS.standardGrid,
    list: QUERY_PRESETS.remoteSelector,
    select: QUERY_PRESETS.remoteSelector,
    item: QUERY_PRESETS.standardGrid,
  },
  agileTribes: {
    keys: {
      domain: ['agile-structures', 'tribes'] as const,
      table: ['agile-structures', 'tribes', 'table'] as const,
      list: ['agile-structures', 'tribes', 'list'] as const,
      select: ['agile-structures', 'tribes', 'select'] as const,
      item: (id: EntityId | null) => ['agile-structures', 'tribes', 'item', id] as const,
    },
    table: QUERY_PRESETS.standardGrid,
    list: QUERY_PRESETS.remoteSelector,
    select: QUERY_PRESETS.remoteSelector,
    item: QUERY_PRESETS.standardGrid,
  },
  agileSquads: {
    keys: {
      domain: ['agile-structures', 'squads'] as const,
      table: ['agile-structures', 'squads', 'table'] as const,
      list: ['agile-structures', 'squads', 'list'] as const,
      select: ['agile-structures', 'squads', 'select'] as const,
      item: (id: EntityId | null) => ['agile-structures', 'squads', 'item', id] as const,
    },
    table: QUERY_PRESETS.standardGrid,
    list: QUERY_PRESETS.remoteSelector,
    select: QUERY_PRESETS.remoteSelector,
    item: QUERY_PRESETS.standardGrid,
  },
  agileChapters: {
    keys: {
      domain: ['agile-structures', 'chapters'] as const,
      table: ['agile-structures', 'chapters', 'table'] as const,
      list: ['agile-structures', 'chapters', 'list'] as const,
      select: ['agile-structures', 'chapters', 'select'] as const,
      item: (id: EntityId | null) => ['agile-structures', 'chapters', 'item', id] as const,
    },
    table: QUERY_PRESETS.standardGrid,
    list: QUERY_PRESETS.remoteSelector,
    select: QUERY_PRESETS.remoteSelector,
    item: QUERY_PRESETS.standardGrid,
  },
  agileGuilds: {
    keys: {
      domain: ['agile-structures', 'guilds'] as const,
      table: ['agile-structures', 'guilds', 'table'] as const,
      list: ['agile-structures', 'guilds', 'list'] as const,
      select: ['agile-structures', 'guilds', 'select'] as const,
      item: (id: EntityId | null) => ['agile-structures', 'guilds', 'item', id] as const,
    },
    table: QUERY_PRESETS.standardGrid,
    list: QUERY_PRESETS.remoteSelector,
    select: QUERY_PRESETS.remoteSelector,
    item: QUERY_PRESETS.standardGrid,
  },
  agileStructures: {
    keys: {
      domain: ['agile-structures'] as const,
      table: ['agile-structures', 'table'] as const,
      list: ['agile-structures', 'list'] as const,
      select: ['agile-structures', 'select'] as const,
      item: (kind: string, id: EntityId | null) => ['agile-structures', 'item', kind, id] as const,
      overview: ['agile-structures', 'overview'] as const,
    },
    table: QUERY_PRESETS.standardGrid,
    list: QUERY_PRESETS.remoteSelector,
    select: QUERY_PRESETS.remoteSelector,
    item: QUERY_PRESETS.standardGrid,
  },
  personFunctionPolicies: {
    keys: {
      domain: ['person-function-policies'] as const,
      table: ['person-function-policies', 'table'] as const,
      list: ['person-function-policies', 'list'] as const,
      select: ['person-function-policies', 'select'] as const,
      item: ['person-function-policies', 'item', 'global'] as const,
    },
    table: QUERY_PRESETS.realtime,
    list: QUERY_PRESETS.remoteSelector,
    select: QUERY_PRESETS.remoteSelector,
    item: QUERY_PRESETS.realtime,
  },
  accessChangeTasks: {
    keys: {
      domain: ['access-change-tasks'] as const,
      table: ['access-change-tasks', 'table'] as const,
      list: ['access-change-tasks', 'list'] as const,
      select: ['access-change-tasks', 'select'] as const,
      item: (id: EntityId) => ['access-change-tasks', 'item', id] as const,
      events: (id: EntityId) => ['access-change-tasks', 'events', id] as const,
      metrics: ['access-change-tasks', 'metrics'] as const,
      governance: ['access-change-tasks', 'governance'] as const,
    },
    table: QUERY_PRESETS.standardGrid,
    list: QUERY_PRESETS.remoteSelector,
    select: QUERY_PRESETS.remoteSelector,
    item: QUERY_PRESETS.realtime,
    governance: QUERY_PRESETS.standardGrid,
  },
  auditLogs: {
    keys: {
      domain: ['audit-logs'] as const,
      table: ['audit-logs', 'table'] as const,
      list: ['audit-logs', 'list'] as const,
      select: ['audit-logs', 'select'] as const,
      item: (id: EntityId) => ['audit-logs', 'item', id] as const,
    },
    table: QUERY_PRESETS.realtime,
    list: QUERY_PRESETS.remoteSelector,
    select: QUERY_PRESETS.remoteSelector,
    item: QUERY_PRESETS.realtime,
  },
  accessRemediationTasks: {
    keys: {
      domain: ['access-remediation-tasks'] as const,
      deviationContext: (id: EntityId) => ['access-remediation-tasks', 'item', 'deviation-context', id] as const,
      table: ['access-remediation-tasks', 'table'] as const,
      list: ['access-remediation-tasks', 'list'] as const,
      select: ['access-remediation-tasks', 'select'] as const,
      item: (id: EntityId) => ['access-remediation-tasks', 'item', id] as const,
      events: (id: EntityId) => ['access-remediation-tasks', 'events', id] as const,
      metrics: ['access-remediation-tasks', 'metrics'] as const,
    },
    table: QUERY_PRESETS.standardGrid,
    list: QUERY_PRESETS.remoteSelector,
    select: QUERY_PRESETS.remoteSelector,
    item: QUERY_PRESETS.realtime,
  },
  executionQueue: {
    keys: {
      domain: ['execution-queue'] as const,
      table: ['execution-queue', 'table'] as const,
      list: ['execution-queue', 'list'] as const,
      select: ['execution-queue', 'select'] as const,
      item: (id: EntityId) => ['execution-queue', 'item', id] as const,
      retryPlan: (id: EntityId) => ['execution-queue', 'item', id, 'retry-plan'] as const,
      trace: (id: EntityId) => ['execution-queue', 'item', id, 'trace'] as const,
      failures: (id: EntityId) => ['execution-queue', 'item', id, 'failures'] as const,
      metrics: ['execution-queue', 'metrics'] as const,
      settings: ['execution-queue', 'settings'] as const,
      commands: ['execution-queue', 'commands'] as const,
      logs: ['execution-queue', 'logs'] as const,
    },
    table: QUERY_PRESETS.instantSelector,
    list: QUERY_PRESETS.remoteSelector,
    select: QUERY_PRESETS.remoteSelector,
    item: QUERY_PRESETS.instantSelector,
  },
  persons: {
    keys: {
      domain: ['persons'] as const,
      table: ['persons', 'table'] as const,
      organizationScopeTable: ['persons', 'table', 'organizationScope'] as const,
      list: ['persons', 'list'] as const,
      select: ['persons', 'select'] as const,
      item: (id: EntityId) => ['persons', id] as const,
      accounts: (id: EntityId) => ['persons', id, 'accounts'] as const,
      accountsTab: (id: EntityId) => ['person-accounts-tab', id] as const,
      accountsTabPrefix: ['person-accounts-tab'] as const,
      accessSummary: (id: EntityId) => ['persons', id, 'access-summary'] as const,
      accessExclusions: (id: EntityId) => ['persons', String(id), 'access-exclusions'] as const,
      currentAccountAccess: (id: EntityId) => ['persons', id, 'current-account-access'] as const,
      formalAssignments: (id: EntityId) => ['persons', id, 'formal-assignments'] as const,
      governance: ['identity-governance', 'governance'] as const,
      organizationalMovements: (id: EntityId) => ['persons', String(id), 'organizational-movements'] as const,
      organizationalMovementHistory: (id: EntityId, movementId: string, page: number, pageSize: number) =>
        ['persons', String(id), 'organizational-movement-history', movementId, page, pageSize] as const,
      organizationalAssignments: (id: EntityId) => ['persons', String(id), 'organization-assignments'] as const,
      laborRoles: (id: EntityId) => ['persons', String(id), 'labor-roles'] as const,
    },
    list: QUERY_PRESETS.remoteSelector,
    select: QUERY_PRESETS.remoteSelector,
    table: QUERY_PRESETS.standardGrid,
    item: QUERY_PRESETS.standardGrid,
    accounts: QUERY_PRESETS.standardGrid,
    accessSummary: QUERY_PRESETS.standardGrid,
    currentAccountAccess: QUERY_PRESETS.realtime,
    governance: QUERY_PRESETS.standardGrid,
    organizationalAssignments: QUERY_PRESETS.standardGrid,
    laborRoles: QUERY_PRESETS.standardGrid,
  },

  responsibles: {
    keys: {
      domain: ['responsibles'] as const,
      table: ['responsibles', 'table'] as const,
      list: ['responsibles', 'list'] as const,
      select: ['responsibles', 'select'] as const,
      item: (id: EntityId) => ['responsibles', id] as const,
    },
    list: QUERY_PRESETS.remoteSelector,
    select: QUERY_PRESETS.remoteSelector,
    table: QUERY_PRESETS.standardGrid,
    item: QUERY_PRESETS.standardGrid,
  },

  organizationUnits: {
    keys: {
      domain: ['organization-units'] as const,
      table: ['organization-units', 'table'] as const,
      list: ['organization-units', 'list'] as const,
      catalog: ['organization-units', 'catalog'] as const,
      select: ['organization-units', 'select'] as const,
      tree: ['organization-units', 'tree'] as const,
      item: (id: EntityId) => ['organization-units', id] as const,
    },
    list: QUERY_PRESETS.remoteSelector,
    select: QUERY_PRESETS.remoteSelector,
    table: QUERY_PRESETS.standardGrid,
    tree: QUERY_PRESETS.standardGrid,
    item: QUERY_PRESETS.standardGrid,
  },

  organizationUnitTypes: {
    keys: {
      domain: ['organization-unit-types'] as const,
      table: ['organization-unit-types', 'table'] as const,
      list: ['organization-unit-types', 'list'] as const,
      select: ['organization-unit-types', 'select'] as const,
      item: (id: EntityId) => ['organization-unit-types', id] as const,
    },
    list: QUERY_PRESETS.remoteSelector,
    select: QUERY_PRESETS.remoteSelector,
    table: QUERY_PRESETS.standardGrid,
    item: QUERY_PRESETS.standardGrid,
  },

  businessProcesses: {
    keys: {
      domain: ['business-processes'] as const,
      table: ['business-processes', 'table'] as const,
      list: ['business-processes', 'list'] as const,
      select: ['business-processes', 'select'] as const,
      item: (id: EntityId) => ['business-processes', 'item', id] as const,
    },
    list: QUERY_PRESETS.remoteSelector,
    select: QUERY_PRESETS.remoteSelector,
    table: QUERY_PRESETS.standardGrid,
    item: QUERY_PRESETS.standardGrid,
  },

  costCenters: {
    keys: {
      domain: ['cost-centers'] as const,
      table: ['cost-centers', 'table'] as const,
      list: ['cost-centers', 'list'] as const,
      select: ['cost-centers', 'select'] as const,
      item: (id: EntityId) => ['cost-centers', id] as const,
    },
    list: QUERY_PRESETS.remoteSelector,
    select: QUERY_PRESETS.remoteSelector,
    table: QUERY_PRESETS.standardGrid,
    item: QUERY_PRESETS.standardGrid,
  },

  certificationCampaigns: {
    keys: {
      domain: ['certification-process'] as const,
      scopeOptionsList: (type: string, previousDimensions: string | null) =>
        ['certification-process', 'list', 'scope-options', type, previousDimensions] as const,
      table: ['certification-process', 'table'] as const,
      tablePage: (page: number, pageSize: number, search: string, status: string, sortBy: string, sortDir: string,
        contextIds: readonly string[], launchingIds: readonly string[]) =>
        ['certification-process', 'table', { page, pageSize, search, status, sortBy, sortDir, contextIds, launchingIds }] as const,
      operational: ['certification-process', 'operational'] as const,
      draft: (id: EntityId | null, mode: 'edit' | 'clone' = 'edit') =>
        ['certification-process', 'draft', id, mode] as const,
      scopeOptions: (
        type: string,
        search: string = '',
        page: number = 1,
        previousDimensions?: unknown
      ) =>
        ['certification-process', 'scope-options', type, search, page, previousDimensions] as const,
    },
    table: QUERY_PRESETS.standardGrid,
    operational: QUERY_PRESETS.realtime,
    draft: QUERY_PRESETS.instantSelector,
    list: QUERY_PRESETS.remoteSelector,
  },

  organizationTree: {
    keys: {
      domain: ['organization-tree'] as const,
      tree: ['organization-tree', 'tree'] as const,
      countsPrefix: ['organization-tree', 'counts'] as const,
      counts: (sourceType: string | null, id: EntityId | null, includeDescendants = true) => ['organization-tree', 'counts', sourceType, id, includeDescendants] as const,
      detail: (sourceType: string | null, id: EntityId | null, tab: string) =>
        ['organization-tree', 'detail', sourceType, id, tab] as const,
      personProfile: (id: EntityId) => ['organization-tree', 'person', id, 'profile'] as const,
      personAccounts: (id: EntityId) => ['organization-tree', 'person', id, 'accounts'] as const,
      personPositions: (id: EntityId) => ['organization-tree', 'person', id, 'positions'] as const,
      personLaborRoles: (id: EntityId) => ['organization-tree', 'person', id, 'labor-roles'] as const,
      personAccess: (id: EntityId) => ['organization-tree', 'person', id, 'access'] as const,
      personAgile: (id: EntityId) => ['organization-tree', 'person', id, 'agile'] as const,
    },
    tree: QUERY_PRESETS.standardGrid,
    detail: QUERY_PRESETS.instantSelector,
  },

  organizationUnitPositions: {
    keys: {
      domain: ['organization-unit-positions'] as const,
      table: ['organization-unit-positions', 'table'] as const,
      list: ['organization-unit-positions', 'list'] as const,
      select: ['organization-unit-positions', 'select'] as const,
      item: (id: EntityId) => ['organization-unit-positions', id] as const,
      contextLaborRoles: (id: EntityId) => ['organization-unit-positions', id, 'labor-roles'] as const,
    },
    list: QUERY_PRESETS.remoteSelector,
    select: QUERY_PRESETS.remoteSelector,
    table: QUERY_PRESETS.standardGrid,
    item: QUERY_PRESETS.standardGrid,
    contextLaborRoles: QUERY_PRESETS.standardGrid,
  },

  positions: {
    keys: {
      domain: ['positions'] as const,
      table: ['positions', 'table'] as const,
      organizationScopeTable: ['positions', 'table', 'organization-scope'] as const,
      list: ['positions', 'list'] as const,
      select: ['positions', 'select'] as const,
      item: (id: EntityId) => ['positions', id] as const,
    },
    list: QUERY_PRESETS.remoteSelector,
    select: QUERY_PRESETS.remoteSelector,
    table: QUERY_PRESETS.standardGrid,
    item: QUERY_PRESETS.standardGrid,
  },

  laborRoles: {
    keys: {
      domain: ['labor-roles'] as const,
      table: ['labor-roles', 'table'] as const,
      organizationScopeTable: ['labor-roles', 'table', 'organization-scope'] as const,
      list: ['labor-roles', 'list'] as const,
      select: ['labor-roles', 'select'] as const,
      item: (id: EntityId) => ['labor-roles', id] as const,
    },
    list: QUERY_PRESETS.remoteSelector,
    select: QUERY_PRESETS.remoteSelector,
    table: QUERY_PRESETS.standardGrid,
    item: QUERY_PRESETS.standardGrid,
  },

  technicalPlatforms: {
    keys: {
      domain: ['technical-platforms'] as const,
      table: ['technical-platforms', 'table'] as const,
      list: ['technical-platforms', 'list'] as const,
      select: ['technical-platforms', 'select'] as const,
      item: (id: EntityId) => ['technical-platforms', String(id)] as const,
    },
    table: QUERY_PRESETS.standardGrid,
    list: QUERY_PRESETS.remoteSelector,
    select: QUERY_PRESETS.remoteSelector,
    item: QUERY_PRESETS.standardGrid,
  },

  connectors: {
    keys: {
      domain: ['connectors'] as const,
      recipientRetentionDefaults: ['connectors', 'recipient-retention-defaults'] as const,
      table: ['connectors', 'table'] as const,
      list: ['connectors', 'list'] as const,
      select: ['connectors', 'select'] as const,
      item: (id: EntityId) => ['connectors', String(id)] as const,
      governedStates: ['connectors', 'governed-states'] as const,
      capabilities: (id: EntityId) => ['connectors', String(id), 'capabilities'] as const,
    },
    table: QUERY_PRESETS.standardGrid,
    list: QUERY_PRESETS.remoteSelector,
    select: QUERY_PRESETS.remoteSelector,
    item: QUERY_PRESETS.standardGrid,
  },

  dashboard: {
    keys: {
      domain: ['dashboard'] as const,
      workbench: (rangeMode: string, from?: string, to?: string, ianaTimeZone?: string) =>
        ['dashboard', 'workbench', rangeMode, from ?? '', to ?? '', ianaTimeZone ?? ''] as const,
      workerMetrics: (userId: EntityId | undefined, canRead: boolean) =>
        ['dashboard', 'worker-metrics', userId ?? '', canRead] as const,
    },
    workbench: {
      staleTime: STALE_TIMES.dynamic,
      gcTime: GC_TIMES.short,
    },
    workerMetrics: {
      staleTime: STALE_TIMES.live,
      gcTime: GC_TIMES.short,
    },
  },
} as const;

/** Consultas del Organigrama: separadas de catálogos globales, fichas y selectores. */
export const ORGANIZATION_CATALOG_QUERY_KEYS = {
  persons: DOMAIN_QUERIES.persons.keys.organizationScopeTable,
  accounts: DOMAIN_QUERIES.accounts.keys.organizationScopeTable,
  positions: DOMAIN_QUERIES.positions.keys.organizationScopeTable,
  laborRoles: DOMAIN_QUERIES.laborRoles.keys.organizationScopeTable,
  technicalRoles: DOMAIN_QUERIES.technicalRoles.keys.organizationScopeTable,
  technicalPermissions: DOMAIN_QUERIES.technicalPermissions.keys.organizationScopeTable,
  agile: DOMAIN_QUERIES.personAgileRoleAssignments.keys.organizationScopeTable,
  tree: DOMAIN_QUERIES.organizationTree.keys.tree,
} as const;

/** Alias canónico para acceso rápido a las claves */
export const QUERY_KEYS = {
  persons: DOMAIN_QUERIES.persons.keys,
  responsibles: DOMAIN_QUERIES.responsibles.keys,
  organizationUnits: DOMAIN_QUERIES.organizationUnits.keys,
  organizationUnitTypes: DOMAIN_QUERIES.organizationUnitTypes.keys,
  businessProcesses: DOMAIN_QUERIES.businessProcesses.keys,
  organizationUnitPositions: DOMAIN_QUERIES.organizationUnitPositions.keys,
  positions: DOMAIN_QUERIES.positions.keys,
  laborRoles: DOMAIN_QUERIES.laborRoles.keys,
  costCenters: DOMAIN_QUERIES.costCenters.keys,
  organizationTree: DOMAIN_QUERIES.organizationTree.keys,
  dashboard: DOMAIN_QUERIES.dashboard.keys,
} as const;
