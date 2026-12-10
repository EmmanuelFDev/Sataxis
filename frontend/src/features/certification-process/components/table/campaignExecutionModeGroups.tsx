import {
  DATA_TABLE_GROUP_BACKGROUNDS,
  type DataTableGroupDefinition,
} from '@/shared/ui/DataTable';
import type { ExecutionMode } from '../../certificationProcessModel';

interface CampaignExecutionModeIconProps {
  color: string;
}

function CampaignExecutionModeIcon({ color }: CampaignExecutionModeIconProps) {
  return (
    <svg width="14" height="14" viewBox="0 0 14 14" fill="none" aria-hidden="true">
      <circle
        cx="7"
        cy="7"
        r="6"
        fill="none"
        stroke={color}
        strokeWidth="1.5"
      />
      <circle
        cx="7"
        cy="7"
        r="2"
        fill="none"
        stroke={color}
        strokeWidth="4"
        strokeDasharray="11.31 22.62"
        strokeDashoffset="2.83"
        transform="rotate(-90 7 7)"
      />
    </svg>
  );
}

/** Presentación compartida por campañas configuradas y ejecutadas. */
export const CAMPAIGN_EXECUTION_MODE_GROUPS = [
  {
    type: 'RunNow',
    title: 'Inmediato',
    backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.success,
    icon: <CampaignExecutionModeIcon color="#55a76a" />,
  },
  {
    type: 'ScheduleOnce',
    title: 'Programado',
    backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.warning,
    icon: <CampaignExecutionModeIcon color="#b9894f" />,
  },
  {
    type: 'Recurring',
    title: 'Recurrente',
    backgroundClassName: DATA_TABLE_GROUP_BACKGROUNDS.info,
    icon: <CampaignExecutionModeIcon color="#7781bc" />,
  },
] satisfies readonly DataTableGroupDefinition<ExecutionMode>[];
