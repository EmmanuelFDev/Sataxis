import type { AnyRecord } from '../../../utils/display';
import type { TechnicalPermissionDraft } from './businessApplicationTypes';
import { connectorKind } from './businessApplicationRecords';
import { parsePermissionSpec } from './applicationTechnicalPermissionModel';

// Los mecanismos estándar se generan y validan en el backend. No convertir textos
// de formularios en comandos ni reemplazar identificadores inválidos por otros.
export function commandTemplatesForDraft(draft: TechnicalPermissionDraft, connector?: AnyRecord | null) {
  return { platformType: draft.platformKind || connectorKind(connector), actionType: draft.actionType,
    executorType: 'ConnectorWorker', grant: draft.grantCommandTemplate,
    revoke: draft.revokeCommandTemplate, validation: draft.verificationCommandTemplate };
}

export function commandTemplatesFor(permission: AnyRecord, connector?: AnyRecord | null) {
  return commandTemplatesForDraft(parsePermissionSpec(permission, connector), connector);
}

export function applyDefaultCommandTemplates(draft: TechnicalPermissionDraft, _connector?: AnyRecord | null): TechnicalPermissionDraft {
  return draft;
}
