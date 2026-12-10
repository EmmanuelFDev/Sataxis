import type { Dispatch, SetStateAction } from 'react';
import type { OrganizationUnitStatus } from '../../organization-units/api/organizationUnitContracts';
import type { EntityId } from '@/shared/entityId';
import type { GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';
import type { GovernedModelTaskResult } from '@/shared/governed-operations/governedModelChangeFeedback';

export type { OrganizationUnitStatus };

export interface OrganizationUnitTypeItem {
  id: EntityId;
  rowVersion: string;
  code: string;
  name: string;
  description: string;
  companyId: EntityId | null;
  status: OrganizationUnitStatus;
  deletionPending?: boolean;
  creationPending?: boolean;
  deletionTaskId?: string | null;
  governedOperations?: GovernedOperationSummary[];
  pendingOperations?: GovernedOperationSummary[];
  governedTask?: GovernedModelTaskResult | null;
}

export interface OrganizationUnitTypeFormState {
  code: string;
  name: string;
  description: string;
  companyId: EntityId | null;
  status: OrganizationUnitStatus;
  operationReason?: string;
}

export interface OrganizationUnitTypeFormProps {
  formData: OrganizationUnitTypeFormState;
  setFormData: Dispatch<SetStateAction<OrganizationUnitTypeFormState>>;
  isEditing: boolean;
  canChangeStatus?: boolean;
  isCreate?: boolean;
  itemId?: EntityId;
  activeTab?: string;
  onActiveTabChange?: (tab: string) => void;
  governedOperations?: GovernedOperationSummary[];
  pendingOperations?: GovernedOperationSummary[];
  errors?: Record<string, string>;
  reasonPolicy?: { mode: 'Hidden' | 'Optional' | 'Required'; requiredByApproval: boolean } | null;
}

export interface OrganizationUnitTypeCreateProps {
  onCreated: (newItem: OrganizationUnitTypeItem) => void;
  onCancel: () => void;
}

export interface OrganizationUnitTypeEditProps {
  id: EntityId;
  isEditing?: boolean;
  onIsEditingChange?: (isEditing: boolean) => void;
  onDelete?: (item: OrganizationUnitTypeItem) => void;
  isDeleting?: boolean;
}

export interface CompanyOption {
  id: EntityId;
  code?: string;
  name: string;
  legalName?: string;
}
