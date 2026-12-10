import type { Dispatch, SetStateAction } from 'react';
import type { EntityId } from '@/shared/entityId';
import type {
  CostCenterDto,
  PersonSummary,
  SaveCostCenterRequest,
} from '../api/costCenterSchemas';
import type { CostCenterFormState } from './costCenterFormSchema';
import type { GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';

export type { PersonSummary };

export type CostCenterStatus = CostCenterDto['status'];

export type CostCenter = Pick<
  CostCenterDto,
  | 'id'
  | 'code'
  | 'name'
  | 'companyId'
  | 'status'
  | 'isDeleted'
  | 'deletionPending'
  | 'creationPending'
  | 'deletionTaskId'
  | 'rowVersion'
> & {
  persons?: PersonSummary[];
  governedOperations?: CostCenterDto['governedOperations'];
  pendingOperations?: CostCenterDto['pendingOperations'];
  governedTask?: CostCenterDto['governedTask'];
};

export type CostCenterSavePayload = SaveCostCenterRequest;

export interface CostCenterFormProps {
  canChangeStatus?: boolean;
  formData: CostCenterFormState;
  setFormData: Dispatch<SetStateAction<CostCenterFormState>>;
  isEditing: boolean;
  isSaving?: boolean;
  deletionPending?: boolean;
  deletionTaskId?: EntityId | null;
  governedOperations?: GovernedOperationSummary[];
  pendingOperations?: GovernedOperationSummary[];
  errors?: Record<string, string>;
  activeTab?: string;
  onActiveTabChange?: (tab: string) => void;
  itemId?: EntityId;
  reasonPolicy?: { mode: 'Hidden' | 'Optional' | 'Required'; requiredByApproval: boolean } | null;
}

export interface CostCenterCreateProps {
  onCreated?: (item: CostCenter) => void;
  onCancel: () => void;
}

export interface CostCenterEditProps {
  id: EntityId;
  isEditing?: boolean;
  onIsEditingChange?: (isEditing: boolean) => void;
  onDelete?: (item: CostCenter) => void;
  isDeleting?: boolean;
}
