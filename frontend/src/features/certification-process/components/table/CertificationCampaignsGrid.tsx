import { useMemo, useState } from 'react';
import { DataGrid } from '@/shared/ui/DataGrid/DataGrid';
import { PillGroup } from '@/shared/ui/FilterBar/PillGroup';
import { RefreshButton } from '@/shared/ui/Buttons/RefreshButton';
import { SearchInput } from '@/shared/ui/Inputs/ExpandableSearchInput';
import {
  CERTIFICATION_CAMPAIGN_STATUS_FILTER_OPTIONS,
  isCertificationCampaignStatusFilter,
  type CertificationCampaignStatusFilter,
  type CampaignRow,
} from '../../certificationProcessModel';
import { getCampaignColumns } from './campaignTableColumns';
import { normalizeSearchText } from '@/shared/utils/textSearch';
import { useDisplayTimeZone } from '@/services/displayTimeZone';

export interface CertificationCampaignsGridProps {
  campaigns: CampaignRow[];
  isLoading: boolean;
  onRefresh: () => void;
  onEdit: (campaign: CampaignRow) => void;
  onClone?: (campaign: CampaignRow) => void;
  onExecute?: (campaign: CampaignRow) => void;
}

/**
 * Grilla DataGrid principal de Campañas de Certificación con Toolbar, búsqueda y filtros.
 */
export function CertificationCampaignsGrid({
  campaigns,
  isLoading,
  onRefresh,
  onEdit,
  onClone,
  onExecute,
}: CertificationCampaignsGridProps) {
  const [search, setSearch] = useState('');
  const [statusFilter, setStatusFilter] = useState<CertificationCampaignStatusFilter>('all');
  const timeZoneIanaId = useDisplayTimeZone();

  const columns = useMemo(
    () =>
      getCampaignColumns({
        onEdit,
        onClone,
        onExecute,
        timeZoneIanaId,
      }),
    [onEdit, onClone, onExecute, timeZoneIanaId]
  );

  const filteredCampaigns = useMemo(() => {
    let result = campaigns;

    // Filtro por estado
    if (statusFilter !== 'all') {
      result = result.filter((c) => c.status === statusFilter);
    }

    // Búsqueda por texto
    if (search.trim()) {
      const q = normalizeSearchText(search);
      result = result.filter(
        (c) =>
          normalizeSearchText(c.code).includes(q) ||
          normalizeSearchText(c.name).includes(q) ||
          normalizeSearchText(c.status).includes(q)
      );
    }

    return result;
  }, [campaigns, statusFilter, search]);

  return (
    <div className="flex flex-col gap-3 w-full h-full">
      <p className="text-secondary-color">Fechas de eventos en {timeZoneIanaId}.</p>
      {/* Barra de Herramientas de la Grilla */}
      <div className="flex flex-col sm:flex-row sm:items-center justify-between gap-3 p-2 rounded-xl border border-soft bg-white  shadow-2xs">
        <div className="flex items-center gap-2 flex-1 max-w-md">
          <SearchInput
            value={search}
            onSearchChange={setSearch}
            placeholder="Buscar por código, nombre o estado..."
          />
        </div>

        <div className="flex items-center gap-2 shrink-0">
          <PillGroup
            groups={{
              id: 'status',
              options: CERTIFICATION_CAMPAIGN_STATUS_FILTER_OPTIONS,
              value: statusFilter,
              onChange: (val: string | number) => {
                const value = String(val);
                if (isCertificationCampaignStatusFilter(value)) setStatusFilter(value);
              },
            }}
          />

          <RefreshButton
            onRefresh={onRefresh}
            loading={isLoading}
          />
        </div>
      </div>

      {/* DataGrid Oficial */}
      <div className="flex-1 w-full border border-soft rounded-xl overflow-hidden bg-white  shadow-2xs">
        <DataGrid<CampaignRow>
          rows={filteredCampaigns}
          columns={columns}
          loading={isLoading}
          getRowId={(row) => row.id}
          rowHeight={40}
          columnHeaderHeight={34}
          size="sm"
          paginationMode="client"
          initialState={{
            pagination: {
              paginationModel: { pageSize: 25, page: 0 },
            },
          }}
        />
      </div>
    </div>
  );
}
