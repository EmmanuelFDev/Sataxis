import type { Dispatch, SetStateAction } from 'react';
import type { EntityId } from '@/shared/entityId';
import type { GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';

import type { GovernedModelTaskResult } from '@/shared/governed-operations/governedModelChangeFeedback';

export type BusinessProcessStatus = 'Active' | 'Inactive';

export interface BusinessProcessItem {
  id: EntityId;
  rowVersion: string;
  companyId: EntityId | null;
  code: string;
  name: string;
  description: string;
  status: BusinessProcessStatus;
  deletionPending?: boolean;
  creationPending?: boolean;
  deletionTaskId?: EntityId | null;
  governedOperations?: GovernedOperationSummary[];
  pendingOperations?: GovernedOperationSummary[];
  governedTask?: GovernedModelTaskResult | null;
}

export interface BusinessProcessFormState {
  companyId: EntityId | null;
  code: string;
  name: string;
  description: string;
  status: BusinessProcessStatus;
  operationReason: string;
}

export interface BusinessProcessFormProps {
  canChangeStatus?: boolean;
  formData: BusinessProcessFormState;
  setFormData: Dispatch<SetStateAction<BusinessProcessFormState>>;
  isEditing: boolean;
  isCreate?: boolean;
  activeTab?: string;
  onActiveTabChange?: (tab: string) => void;
  governedOperations?: GovernedOperationSummary[];
  pendingOperations?: GovernedOperationSummary[];
  errors?: Record<string, string>;
  itemId?: EntityId;
}
