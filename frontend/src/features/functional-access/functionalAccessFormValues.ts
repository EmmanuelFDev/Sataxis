import type { EnterpriseLookupItem } from '../catalog/EnterpriseLookupPicker';
import type { TechnicalAccessItem } from '../catalog/technicalAccessTypes';
import { emptyPermission, emptyRole } from './functionalAccessModel';
import type { TechnicalPermissionDraft, TechnicalRoleDraft } from './functionalAccessTypes';

export interface FunctionalAccessFormValues {
  technicalRoleDraft: TechnicalRoleDraft;
  technicalPermissionDraft: TechnicalPermissionDraft;
  technicalRolePermissions: TechnicalAccessItem[];
  includedTechnicalRoles: TechnicalAccessItem[];
  technicalPlatform: EnterpriseLookupItem[];
  application: EnterpriseLookupItem[];
  connector: EnterpriseLookupItem[];
}

export function emptyFunctionalAccessForm(): FunctionalAccessFormValues {
  return {
    technicalRoleDraft: emptyRole(),
    technicalPermissionDraft: emptyPermission(),
    technicalRolePermissions: [],
    includedTechnicalRoles: [],
    technicalPlatform: [],
    application: [],
    connector: [],
  };
}
