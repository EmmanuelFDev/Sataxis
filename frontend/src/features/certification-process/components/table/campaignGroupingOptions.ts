import type { DataTableGroupingOption } from '@/shared/ui/DataTable';

export type CampaignGroupingMode = 'mode' | 'status' | 'none';

export const CAMPAIGN_GROUPING_OPTIONS = [
  {
    value: 'mode',
    label: 'Modo',
    description: 'Inmediato, programado o recurrente.',
  },
  {
    value: 'status',
    label: 'Estado',
    description: 'Separa cada estado real de la campaña.',
  },
  {
    value: 'none',
    label: 'Sin grupo',
    description: 'Muestra una única lista sin separadores.',
  },
] satisfies readonly DataTableGroupingOption<CampaignGroupingMode>[];
