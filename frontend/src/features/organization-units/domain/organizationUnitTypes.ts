import type { Dispatch, SetStateAction } from 'react';
import type { EntityId } from '@/shared/entityId';
import type { OrganizationUnit } from '../api/organizationUnitContracts';
import type { OrganizationUnitFormState } from './organizationUnitFormSchema';

export type OrganizationUnitStatus = OrganizationUnit['status'];
export type OrganizationUnitStatusFilter = 'all' | OrganizationUnitStatus;
export type OrganizationUnitSortColumn = 'code' | 'name' | 'typeName' | 'company' | 'status';

import type {
  PersistedOrganizationUnitPosition,
} from './organizationUnitPositionsEditorTypes';
import type { ListSelectorItem } from '@/shared/ui/ItemListSelector';
import type { GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';

export interface OrganizationUnitFormProps {
  formData: OrganizationUnitFormState;
  setFormData: Dispatch<SetStateAction<OrganizationUnitFormState>>;
  isEditing: boolean;
  isSaving?: boolean;
  deletionPending?: boolean;
  deletionTaskId?: string | null;
  governedOperations?: GovernedOperationSummary[];
  pendingOperations?: GovernedOperationSummary[];
  itemId?: EntityId;
  errors?: Partial<Record<keyof OrganizationUnitFormState, string>>;
  reasonPolicy?: { mode: 'Hidden' | 'Optional' | 'Required'; requiredByApproval: boolean } | null;
  activeTab?: string;
  onActiveTabChange?: (tab: string) => void;
  selectedPositionIds?: string[];
  additionalRoleIdsByPositionId?: Record<string, string[]>;
  persistedRelationsByPositionId?: Record<string, PersistedOrganizationUnitPosition>;
  onSelectedPositionIdsChange?: (ids: string[]) => void;
  onAdditionalRolesChange?: (positionId: string, laborRoleIds: string[]) => void;
  onAddAdditionalRolesToPositions?: (positionIds: string[], roleIds: string[]) => void;
  isPositionsLoading?: boolean;
  positionsError?: unknown;
  positionOperationErrorsByPositionId?: Record<string, string>;
  onRetryPositions?: () => void;
  initialDiscoveredPositions?: ListSelectorItem[];
  onPositionDiscovered?: (item: ListSelectorItem) => void;
  positionsListMode?: 'flat' | 'dual';
}

export interface OrganizationUnitCreateProps {
  onCreated?: () => void;
  onCancel?: () => void;
}

export interface OrganizationUnitEditProps {
  id: EntityId;
  isEditing?: boolean;
  onIsEditingChange?: (isEditing: boolean) => void;
  onDelete?: (item: OrganizationUnit) => void;
  isDeleting?: boolean;
}
