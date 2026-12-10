import type { LabItem } from '../hooks/useLabItemsQuery';

export type LabItemPriority = 'Alta' | 'Media' | 'Baja';
export type LabItemBadge = 'Bug' | 'Feature' | 'Security';

export interface LabItemFormState {
  title: string;
  subtitle: string;
  description: string;
  priority: LabItemPriority;
  badge: string;
  notifyTeam: boolean;
  isCritical: boolean;
  selectedPeopleIds: string[];
  selectedOrgIds: string[];
  selectedDualIds: string[];
  selectedOrgTypeIds?: string[];
  selectedOrgTypeDualIds?: string[];
}


export interface LabItemFormProps {
  formData: LabItemFormState;
  setFormData: React.Dispatch<React.SetStateAction<LabItemFormState>>;
  isEditing: boolean;
  isCreate?: boolean;
  itemId?: number;
  activeTab?: string;
  onActiveTabChange?: (tab: string) => void;
}

export interface LabItemCreateProps {
  onCreated: (newItem: Omit<LabItem, 'id'>) => void;
  onCancel: () => void;
}

export interface LabItemEditProps {
  item: LabItem;
  isEditing?: boolean;
  onIsEditingChange?: (isEditing: boolean) => void;
  onDelete?: (item: LabItem) => void | Promise<boolean | void>;
}
