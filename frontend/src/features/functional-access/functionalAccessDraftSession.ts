import type { EnterpriseLookupItem } from '@/features/catalog/EnterpriseLookupPicker';
import type { TechnicalAccessItem } from '@/features/catalog/technicalAccessTypes';
import type { FunctionalAccessFormValues } from './functionalAccessFormValues';
import type { TechnicalPermissionDefinition, TechnicalRoleDefinition } from './functionalAccessDefinitions';
import type { TechnicalPermissionModel, TechnicalRoleModel } from './functionalAccessTypes';

export type FunctionalAccessDraftSave =
  | { kind: 'technicalroles'; id: string | null; values: FunctionalAccessFormValues; definition: TechnicalRoleDefinition; rowVersion: string; original: TechnicalRoleModel | null }
  | { kind: 'technicalpermissions'; id: string | null; values: FunctionalAccessFormValues; definition: TechnicalPermissionDefinition; rowVersion: string; original: TechnicalPermissionModel | null };

export interface FunctionalAccessDraftSession {
  application: EnterpriseLookupItem;
  isNewApplication?: boolean;
  connectors: EnterpriseLookupItem[];
  model?: TechnicalRoleModel | TechnicalPermissionModel;
  permissions: TechnicalAccessItem[];
  roles: TechnicalAccessItem[];
  onSave: (draft: FunctionalAccessDraftSave) => void;
}
