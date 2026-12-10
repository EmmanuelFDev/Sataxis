import { AdaptiveGrid } from '@/shared/ui/AdaptiveGrid';
import {
  LabelAccordion,
  LinearPropertyRow,
} from '@/shared/ui/LabelAccordion/LabelAccordion';
import { SplitLayout } from '@/shared/ui/SplitLayout/SplitLayout';
import { useModalSelection } from '@/shared/hooks/useModalSelection';
import { useModalManager } from '@/shared/ui/SplitLayout/useModalManager';
import { Clock, Cpu, Server, ShieldCheck } from 'lucide-react';
import React, { useCallback, useEffect, useMemo } from 'react';
import type { WorkerNode } from '../../domain/workerOperation.types';
import { useWorkerAuxiliaryDetailNavigation } from '../../hooks/useWorkerAuxiliaryDetailNavigation';
import { useWorkerMetricsQuery } from '../../hooks/useWorkerMetricsQuery';
import { useWorkerSettingsQuery } from '../../hooks/useWorkerSettingsQuery';
import { getWorkerNodeColumns } from './workerNodeColumns';
import { WorkerNodeDetail } from './WorkerNodeDetail';

export interface WorkerNodesCatalogProps {
  className?: string;
  breadcrumbActionsSlot?: React.ReactNode;
}

export const WorkerNodesCatalog: React.FC<WorkerNodesCatalogProps> = ({
  className = '',
  breadcrumbActionsSlot,
}) => {
  const settingsQuery = useWorkerSettingsQuery();
  const metricsQuery = useWorkerMetricsQuery();

  const settings = settingsQuery.data ?? null;
  const nodes = (metricsQuery.data?.workers ?? []) as WorkerNode[];
  const isLoading = settingsQuery.isLoading || metricsQuery.isLoading;

  const columns = useMemo(() => getWorkerNodeColumns(), []);

  const rows = useMemo(() => {
    return nodes.map((node, index) => ({
      ...node,
      id: node.workerName || `worker-${index}`,
    }));
  }, [nodes]);
  const detailNavigation = useWorkerAuxiliaryDetailNavigation({
    items: rows,
    idKey: 'workerNodeId',
    tab: 'workers',
    scope: 'worker:node',
  });
  const modalManager = useModalManager<WorkerNode & { id: string }>();

  const selectionManager = useMemo(() => ({
    openViewById: async () => {
      if (!detailNavigation.selectedItem) return false;
      return modalManager.openView(detailNavigation.selectedItem);
    },
    openEditById: async () => {
      if (!detailNavigation.selectedItem) return false;
      return modalManager.openView(detailNavigation.selectedItem);
    },
    closeModal: () => modalManager.closeModal(),
  }), [detailNavigation.selectedItem, modalManager]);

  useModalSelection({
    manager: selectionManager,
    id: detailNavigation.selectedId,
    mode: detailNavigation.selectedId ? 'view' : null,
    ready: !detailNavigation.selectedId || Boolean(detailNavigation.selectedItem),
    closeWhenUnselected: true,
    onRejected: () => {
      if (modalManager.selectedId === null) detailNavigation.clearSelection();
    },
  });

  useEffect(() => {
    if (
      !detailNavigation.selectedId
      || !metricsQuery.isSuccess
      || detailNavigation.selectedItem
    ) return;
    void modalManager.closeModal(true);
    detailNavigation.clearSelection();
  }, [detailNavigation, metricsQuery.isSuccess, modalManager]);

  const handleCloseDetail = useCallback(async (force = false) => {
    const closed = await modalManager.closeModal(force);
    if (closed) detailNavigation.clearSelection();
    return closed;
  }, [detailNavigation, modalManager]);

  const navigationManager = useMemo(() => ({
    ...modalManager,
    openView: async (node: WorkerNode & { id: string }) => {
      detailNavigation.selectItem(node);
      return true;
    },
    openEdit: async (node: WorkerNode & { id: string }) => {
      detailNavigation.selectItem(node);
      return true;
    },
    handleEdit: async (node: WorkerNode & { id: string }) => {
      detailNavigation.selectItem(node);
      return true;
    },
    closeModal: handleCloseDetail,
  }), [detailNavigation, handleCloseDetail, modalManager]);

  /*   const handleRefresh = async () => {
      await Promise.all([settingsQuery.refetch(), metricsQuery.refetch()]);
    }; */

  return (
    <div className={`flex flex-col flex-1 h-full min-h-0 gap-3 ${className}`}>
      {/* Configuración del servicio en formato minimal drawer con LinearPropertyRow */}
      <div className="shrink-0 px-4 pt-4">
        <LabelAccordion
          title="Configuración del servicio"
          defaultOpen={false}
        >
          <AdaptiveGrid
            cols={{ base: 1, md: 2 }}
            breakpoints={{ md: 660 }}
            gap="gap-x-10 gap-y-0"
            className="items-start"
          >
            <div>
              <LinearPropertyRow
                label="Intervalo de lectura"
                icon={<Clock className="w-3.5 h-3.5" />}
                tooltip="Frecuencia en segundos con la que el Worker consulta nuevas tareas pendientes."
              >
                <span>{settings?.pollIntervalSeconds != null ? `${settings.pollIntervalSeconds} seg.` : '—'}</span>
              </LinearPropertyRow>

              <LinearPropertyRow
                label="Timeout de bloqueo"
                icon={<ShieldCheck className="w-3.5 h-3.5" />}
                tooltip="Minutos máximos que un Worker puede retener una tarea antes de que sea liberada por inactividad."
              >
                <span>{settings?.lockMinutes != null ? `${settings.lockMinutes} min.` : '—'}</span>
              </LinearPropertyRow>
            </div>

            <div>
              <LinearPropertyRow
                label="Versión config."
                icon={<Cpu className="w-3.5 h-3.5" />}
                tooltip="Versión actual de los parámetros de configuración del Worker."
              >
                <span>{settings?.configVersion != null ? `v${settings.configVersion}` : '—'}</span>
              </LinearPropertyRow>

              <LinearPropertyRow
                label="Hilos / Log"
                icon={<Server className="w-3.5 h-3.5" />}
                tooltip="Hilos de procesamiento en paralelo y nivel de logging del servicio."
              >
                <span>{settings?.threads != null ? `${settings.threads} hilos` : '—'} ({settings?.logLevel || 'Info'})</span>
              </LinearPropertyRow>
            </div>
          </AdaptiveGrid>
        </LabelAccordion>
      </div>

      {/* Tabla estándar usando SplitLayout con layoutMode="drawer" que llena todo el alto */}
      <div className="flex-1 flex flex-col min-h-0 h-full pt-0 border-t border-soft">
        <SplitLayout<WorkerNode & { id: string }>
          rows={rows}
          columns={columns}
          getRowId={(row) => row.id}
          getItemTitle={(row) => row.workerName}
          total={rows.length}
          page={1}
          pageSize={Math.max(10, rows.length)}
          layoutMode="drawer"
          breadcrumbActionsSlot={breadcrumbActionsSlot}
          loading={isLoading}
          paginationMode="normal"
          showListHeader={false}
          manager={navigationManager}
          selected={detailNavigation.selectedItem}
          onSelect={(row) => {
            if (row) detailNavigation.selectItem(row);
            else detailNavigation.clearSelection();
          }}
          entitySingular="instancia"
          entityPlural="instancias"
          /*    actionsSlot={
               <RefreshButton onRefresh={() => void handleRefresh()} loading={isLoading} />
             } */
          editSlot={(selectedNode) =>
            selectedNode ? (
              <WorkerNodeDetail node={selectedNode} settings={settings} />
            ) : null
          }
        />
      </div>
    </div>
  );
};
