import { useMemo } from 'react';
import { useNavigate } from 'react-router-dom';
import { Download, FileJson, MoreHorizontal, Rows3 } from 'lucide-react';
import { ActionContextMenu } from '@/shared/ui/ActionContextMenu/ActionContextMenu';
import type { SelectionActionOption } from '@/shared/ui/SelectionActions/SelectionActions.types';
import type { WorkerLogRow } from '../domain/workerLog.types';
import { toCsv } from '../domain/workerLogPresentation';
import { technicalJsonForDisplay } from '@/utils/display';

function downloadLogs(logs: WorkerLogRow[], format: 'csv' | 'json') {
  const exportedLogs = logs.map(({ id: rowId, ...log }) => {
    void rowId;
    return log;
  });
  const content = format === 'json' ? technicalJsonForDisplay(exportedLogs) : toCsv(exportedLogs);
  const mime = format === 'json' ? 'application/json;charset=utf-8' : 'text/csv;charset=utf-8';
  const url = URL.createObjectURL(new Blob([content], { type: mime }));
  const anchor = document.createElement('a');
  anchor.href = url;
  anchor.download = `sataxis-worker-logs-${new Date().toISOString().slice(0, 10)}.${format}`;
  document.body.appendChild(anchor);
  anchor.click();
  anchor.remove();
  URL.revokeObjectURL(url);
}

export function WorkerLogsPageActions({ logs }: { logs: WorkerLogRow[] }) {
  const navigate = useNavigate();
  const disabled = logs.length === 0;
  const actions = useMemo<SelectionActionOption[]>(() => [
    {
      id: 'export-csv',
      label: 'Exportar página en CSV',
      icon: <Download className="size-4" />,
      minSelections: 0,
      disabled,
      disabledTooltip: 'No hay eventos visibles para exportar.',
      onClick: () => downloadLogs(logs, 'csv'),
    },
    {
      id: 'export-json',
      label: 'Exportar detalle técnico',
      icon: <FileJson className="size-4" />,
      minSelections: 0,
      disabled,
      disabledTooltip: 'No hay eventos visibles para exportar.',
      onClick: () => downloadLogs(logs, 'json'),
    },
    {
      id: 'worker-operations',
      label: 'Ir al monitor de colas',
      icon: <Rows3 className="size-4" />,
      minSelections: 0,
      separator: true,
      onClick: () => navigate('/worker-operations'),
    },
  ], [disabled, logs, navigate]);

  return (
    <ActionContextMenu
      actions={actions}
      selectedCount={0}
      align="end"
      side="bottom"
      title="Más acciones"
      icon={<MoreHorizontal className="size-4" />}
    />
  );
}
