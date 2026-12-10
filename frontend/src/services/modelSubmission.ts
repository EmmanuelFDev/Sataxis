export interface ModelSubmissionReceipt {
  id: string;
  applicationStatus: 'Accepted' | 'PendingReason' | 'PendingApproval' | 'Scheduled' | 'Applied' | 'Failed' | 'Withdrawn' | 'Rejected';
  approvalStatus: string;
}

const catalogs = new Set([
  'sysusers', 'sysgroups', 'sysroles', 'sysuserroles', 'sysusergroups', 'sysgrouproles', 'businessprocesses',
  'costcenters', 'organizationunittypes', 'companies', 'matrixgroups', 'matrixtemplates', 'securitymatrices',
  'sodrules', 'reports', 'scheduledjobs', 'accessgovernancepolicies', 'actiongovernancepolicies', 'technicalplatforms',
]);

const resourceId = '[a-f0-9-]{36}';
const editRoutes = new RegExp(
  '^(?:'
  + `(?:persons|technicalconnections|connectors)/${resourceId}`
  + `|(?:applications|businessapplications)/${resourceId}(?:/definition)?`
  + `|positions/${resourceId}(?:/laborrolemodel)?|laborroles/${resourceId}/model`
  + `|technicalaccessmodels/(?:technicalroles|technicalpermissions)/${resourceId}`
  + `|agile/(?:(?:tribes|squads|chapters|guilds)/${resourceId}|roles/${resourceId}/model)`
  + `|persons/${resourceId}/applicationconnectoraccountrecipients/accounts/${resourceId}(?:/model)?`
  + `|organizationtree/admin/nodes/unit/${resourceId}`
  + ')$',
);

export function modelSubmissionKey(path: string, options: RequestInit) {
  const method = options.method?.toUpperCase() ?? '';
  if (!['POST', 'PUT', 'PATCH', 'DELETE'].includes(method)
      || (options.body != null && typeof options.body !== 'string')) return;
  const parts = path.split('?')[0].toLowerCase().split('/').filter(Boolean);
  if (parts.shift() !== 'api') return;
  const key = () => new Headers(options.headers).get('Idempotency-Key') ?? globalThis.crypto?.randomUUID?.();
  if ((method === 'PUT' || method === 'PATCH') && editRoutes.test(parts.join('/'))) return key();
  const catalog = parts.shift();
  if (catalog === 'applications' || catalog === 'businessapplications') {
    const relation = parts.slice(1).join('/');
    if (parts[0]?.match(/^[a-f0-9-]{36}$/)
        && ((method === 'POST' && relation === 'connectors')
          || (method === 'DELETE' && relation.match(/^connectors\/[a-f0-9-]{36}$/)))) return key();
  }
  if (catalog === 'persons' && method === 'PUT'
      && /^[a-f0-9-]{36}\/applicationconnectoraccountrecipients\/mainaccount$/.test(parts.join('/'))) return key();
  if ((catalog === 'connectors' || catalog === 'persons') && method === 'POST'
      && /^[a-f0-9-]{36}\/update$/.test(parts.join('/'))) return key();
  if (catalog === 'certificationcampaigns' && method !== 'DELETE') return;
  if (catalog === 'certificationworkbench') {
    if (parts.join('/') !== 'draft' && !/^campaigns\/[a-f0-9-]{36}\/(draft|clone)$/.test(parts.join('/'))) return;
    return key();
  }
  if (catalog === 'accesschangetasks') {
    if (parts.shift() !== 'actiongovernance' || parts.shift() !== 'policies') return;
  } else if (!catalog || (!catalogs.has(catalog) && catalog !== 'certificationcampaigns')) return;
  if (parts.length && !/^[a-f0-9-]{36}$/.test(parts[0])) return;
  const action = parts.slice(1).join('/');
  if (!['', 'update', 'delete', 'enable', 'disable', 'sysroles/sync', 'sysgroups/sync'].includes(action)) return;
  return key();
}

export class ModelSubmissionRecovered extends Error {
  constructor(readonly receipt: ModelSubmissionReceipt) {
    const description = {
      Applied: 'El cambio ya se aplicó. Actualizá los datos antes de editar.',
      Failed: 'Falló la aplicación. Podés reintentar o retirar la propuesta desde la ficha.',
      PendingApproval: 'La propuesta ya quedó pendiente de aprobación.',
      Accepted: 'La propuesta ya se registró y su aplicación está por confirmar.',
      PendingReason: 'La propuesta ya se registró y requiere Motivo.',
      Scheduled: 'La propuesta ya quedó programada.',
      Withdrawn: 'La propuesta fue retirada.',
      Rejected: 'La propuesta fue rechazada.',
    }[receipt.applicationStatus];
    super(`${description} Consultá la ficha ${receipt.id} en Tareas de cambios. No repitas el envío.`);
    this.name = 'ModelSubmissionRecovered';
  }
}
