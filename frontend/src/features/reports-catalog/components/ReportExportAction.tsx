import { UiTooltip } from '@/components/tooltip/tooltip';
import Button from '@/components/ui/AxisButton/Button';
import { Popover, PopoverContent, PopoverTrigger } from '@/components/ui/popover';
import CustomSelect from '@/components/ui/selects/CustomSelect/CustomSelect';
import { ChevronDown, Download, Loader2 } from 'lucide-react';
import { useEffect, useId, useState } from 'react';
import { useToastNotification } from '@/shared/hooks/useToastNotification';
import {
  reportExportFormatAdjustmentNotice,
  reportExportFormatOptions,
  resolveReportExportFormat,
} from '../reportExportCapacity';
import type { ReportExportCapabilities } from '../reportsCatalogTypes';

interface ReportExportActionProps {
  format: string;
  capabilities: ReportExportCapabilities;
  disabled?: boolean;
  pending?: boolean;
  onFormatChange: (format: string) => void;
  onExport: () => void | Promise<void>;
}

export function ReportExportAction({
  format,
  capabilities,
  disabled = false,
  pending = false,
  onFormatChange,
  onExport,
}: ReportExportActionProps) {
  const [open, setOpen] = useState(false);
  const [submitting, setSubmitting] = useState(false);
  const { notifyInformation } = useToastNotification();
  const panelId = useId();
  const blocked = disabled || pending || submitting;
  const isExporting = pending || submitting;
  const triggerLabel = isExporting ? 'Generando…' : 'Exportar';
  const tooltip = isExporting
    ? 'El Worker está generando el archivo.'
    : disabled
      ? 'El reporte no admite nuevas exportaciones en este momento.'
      : 'Seleccionar el formato y exportar.';
  const formatOptions = reportExportFormatOptions(capabilities);
  const effectiveFormat = resolveReportExportFormat(capabilities, format);
  const formatAvailable = effectiveFormat !== '';

  useEffect(() => {
    if (!effectiveFormat || effectiveFormat === format) return;
    onFormatChange(effectiveFormat);
    const notice = reportExportFormatAdjustmentNotice(capabilities);
    if (notice) notifyInformation(
      notice.title,
      notice.subtitle,
      5000,
      'report-export-format-adjusted',
    );
  }, [capabilities, effectiveFormat, format, notifyInformation, onFormatChange]);

  const confirmExport = async () => {
    setSubmitting(true);
    try {
      await onExport();
      setOpen(false);
    } finally {
      setSubmitting(false);
    }
  };

  return (
    <Popover open={open && !blocked} onOpenChange={setOpen}>
      <UiTooltip text={tooltip} disabled={open && !blocked} suppressAfterClick>
        <PopoverTrigger asChild>
          <Button
            variant="ghost"
            size="xs"
            aria-label="Exportar reporte"
            disabled={blocked}
            className="dashboard-action-btn gap-1 !px-2 text-xs font-medium text-secondary-color"
          >
            {isExporting ? <Loader2 className="size-3.5 animate-spin" /> : <Download className="size-3.5" />}
            <span className="hidden lg:inline">{triggerLabel}</span>
            <ChevronDown className="size-3" />
          </Button>
        </PopoverTrigger>
      </UiTooltip>
      <PopoverContent
        side="bottom"
        align="end"
        sideOffset={6}
        collisionPadding={12}
        aria-labelledby={panelId}
        className="flex max-h-[min(600px,var(--radix-popover-content-available-height))] w-96 max-w-[calc(100vw-24px)] flex-col overflow-hidden border-soft text-primary-color"
      >
        <div className="shrink-0">
          <p id={panelId} className="text-sm font-semibold text-primary-color">Configurar exportación</p>
          <p className="mt-1 text-xs leading-relaxed text-secondary-color">El archivo conserva los filtros y el orden aplicados en la tabla.</p>
        </div>

        <div className="mt-3 flex shrink-0 items-end gap-2">
          <label className="min-w-0 flex-1 text-xs font-medium text-secondary-color" htmlFor={`${panelId}-format`}>
            Formato
            <CustomSelect
              id={`${panelId}-format`}
              name="report-export-format"
              value={effectiveFormat}
              onChange={event => onFormatChange(event.target.value)}
              options={formatOptions}
              size="full"
              className="mt-1"
              contentClassName="z-[100000]"
            />
          </label>
        </div>

        <div className="mt-3 flex shrink-0 justify-end border-t border-soft pt-3">
          <Button variant="primary" size="sm" disabled={!formatAvailable || blocked} onClick={() => void confirmExport()}>
            {submitting ? <Loader2 className="size-3.5 animate-spin" /> : <Download className="size-3.5" />}
            Exportar
          </Button>
        </div>
      </PopoverContent>
    </Popover>
  );
}
