import { useQuery } from '@tanstack/react-query';
import { X } from 'lucide-react';
import { Button } from '@/components/ui/button';
import { Drawer, DrawerContent } from '@/components/ui/drawer';
import { api } from '@/services/api';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { DetailHeader } from '@/shared/ui/DetailHeader';
import { CellTextStack } from '@/shared/ui/CellTextStack/CellTextStack';
import { Pill } from '@/shared/ui/Pill/Pill';
import type { ReportDefinition } from '../reportsCatalogTypes';

interface ReportDefinitionDetail extends ReportDefinition {
  description: string; category: string; defaultFormat: string; queryType: string;
}

export function ReportDefinitionViewDrawer({ id, onClose }: { id: string; onClose: () => void }) {
  const query = useQuery({
    ...DOMAIN_QUERIES.reportDefinitions.item,
    queryKey: DOMAIN_QUERIES.reportDefinitions.keys.item(id),
    queryFn: ({ signal }) => api.raw<ReportDefinitionDetail>(`/api/reports/${encodeURIComponent(id)}`, { signal: signal }),
  });
  const report = query.data;
  const fields = report ? [
    { label: 'Código', value: report.code },
    { label: 'Descripción', value: report.description },
    { label: 'Categoría', value: report.category },
    { label: 'Formato predeterminado', value: report.defaultFormat },
  ] : [];
  return <Drawer open swipeDirection="right" onOpenChange={open => { if (!open) onClose(); }}>
    <DrawerContent style={{ width: '38rem', maxWidth: '96vw' }} className="m-2 flex flex-col overflow-hidden rounded-2xl border border-soft bg-main-container p-0 outline-none">
      <DetailHeader><div className="flex items-center justify-between gap-3"><h2 className="text-lg font-semibold text-primary-color">{report?.name ?? 'Detalle del reporte'}</h2>
        <Button variant="ghost" size="icon" aria-label="Cerrar detalle del reporte" onClick={onClose}><X className="size-4" /></Button>
      </div></DetailHeader>
      <div className="p-5 flex flex-col gap-4 overflow-y-auto">
        {query.isPending && <p className="text-secondary-color">Cargando reporte…</p>}
        {(query.isError || report?.isDeleted) && <p role="alert" className="text-secondary-color">El reporte no está disponible o ya no tenés permiso para consultarlo.</p>}
        {report && !report.isDeleted && !query.isError && <><Pill variant="slate">{report.isActive ? 'Activo' : 'Inactivo'}</Pill>
          {fields.filter(field => field.value).map(field => <CellTextStack key={field.label} primary={field.label} secondary={field.value}
            className="!h-auto" primaryClassName="!text-xs font-medium text-secondary-color"
            secondaryClassName="!whitespace-pre-wrap !overflow-visible text-sm text-primary-color font-normal" />)}
        </>}
      </div>
    </DrawerContent>
  </Drawer>;
}
