import {
  PriorityHighIcon,
  PriorityLowIcon,
  PriorityMediumIcon,
} from '@/shared/ui/Pill/CriticidadIndicator';
import type { SingleSelectTableFilterDefinition, TableFilterOption } from './tableFilterTypes';

export const CRITICALITY_FILTER_OPTIONS: readonly TableFilterOption[] = [
  { value: 'all', label: 'Toda criticidad', icon: <PriorityHighIcon /> },
  { value: 'Critical', label: 'Crítica', icon: <PriorityHighIcon className="text-red-400" /> },
  { value: 'High', label: 'Alta', icon: <PriorityHighIcon /> },
  { value: 'Medium', label: 'Media', icon: <PriorityMediumIcon /> },
  { value: 'Low', label: 'Baja', icon: <PriorityLowIcon /> },
];

interface CreateCriticalityTableFilterOptions {
  id?: string;
  value: string;
  onValueChange: (value: string) => void;
}

/** Fuente canónica para que todos los filtros de criticidad compartan etiquetas e iconografía. */
export function createCriticalityTableFilter({
  id = 'criticality',
  value,
  onValueChange,
}: CreateCriticalityTableFilterOptions): SingleSelectTableFilterDefinition {
  return {
    kind: 'single-select',
    id,
    label: 'Criticidad',
    icon: <PriorityHighIcon />,
    value,
    emptyValue: 'all',
    options: CRITICALITY_FILTER_OPTIONS,
    onValueChange,
  };
}
