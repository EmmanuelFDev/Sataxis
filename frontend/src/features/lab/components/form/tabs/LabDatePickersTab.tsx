import { useState } from 'react';
import { addDays } from 'date-fns';
import { Sparkles } from 'lucide-react';
import type { DateRange } from 'react-day-picker';
import { DatePicker } from '@/components/ui/DatePicker';
import { TimePicker } from '@/components/ui/TimePicker';
import { FormLayout } from '@/shared/ui/FormLayout';
import { LabSection } from '../../ui/LabSection';

export function LabDatePickersTab() {
  // 1. Single Date Picker
  const [singleDate, setSingleDate] = useState<Date | undefined>(new Date());

  // 2. Date Range Picker
  const [dateRange, setDateRange] = useState<DateRange | undefined>({
    from: new Date(),
    to: addDays(new Date(), 7),
  });

  // 3. Date with Time
  const [dateTimeDate, setDateTimeDate] = useState<Date | undefined>(new Date());
  const [timeValue, setTimeValue] = useState<string>('09:30');

  // 4. Inline Calendar State
  const [inlineDate, setInlineDate] = useState<Date | undefined>(new Date());

  return (
    <div className="flex flex-col gap-5">
      <div className="flex flex-col gap-0.5">
        <FormLayout.Title>Laboratorio de Selectores de Fecha</FormLayout.Title>
        <FormLayout.Subtitle>
          Demostración de variantes de selección de fechas, rangos, horarios y presets utilizando los componentes del sistema.
        </FormLayout.Subtitle>
      </div>

      <div className="grid grid-cols-1 md:grid-cols-2 gap-6">
        {/* ─── 1. Single Date Picker ────────────────────────────────────── */}
        <LabSection
          title="1. Selector de Fecha Simple"
          description="Selección individual de fecha con popover y atajos rápidos configurables."
        >
          <div className="flex flex-col gap-2 w-full">
            <label className="text-xs text-secondary-color font-medium">Fecha de vencimiento</label>
            <DatePicker
              value={singleDate}
              onChange={setSingleDate}
              shortcuts
            />
          </div>
        </LabSection>

        {/* ─── 2. Date Range Picker ─────────────────────────────────────── */}
        <LabSection
          title="2. Selector de Rango de Fechas"
          description="Selección de períodos con presets rápidos configurables."
        >
          <div className="flex flex-col gap-2 w-full">
            <label className="text-xs text-secondary-color font-medium">Período de auditoría / ejecución</label>
            <DatePicker
              mode="range"
              value={dateRange}
              onChange={setDateRange}
              shortcuts
            />
          </div>
        </LabSection>

        {/* ─── 3. Date & Time Picker ────────────────────────────────────── */}
        <LabSection
          title="3. Fecha y Hora"
          description="Combinación de fecha mediante popover y hora con control nativo."
        >
          <div className="grid grid-cols-2 gap-2 w-full">
            <div className="flex flex-col gap-1">
              <label className="text-xs text-secondary-color font-medium">Fecha</label>
              <DatePicker
                value={dateTimeDate}
                onChange={setDateTimeDate}
                placeholder="Elegir fecha"
                formatPattern="d MMM yyyy"
              />
            </div>

            <div className="flex flex-col gap-1">
              <label className="text-xs text-secondary-color font-medium">Horario</label>
              <TimePicker
                value={timeValue}
                onChange={setTimeValue}
              />
            </div>
          </div>
        </LabSection>

        {/* ─── 4. Inline Embedded Calendar ──────────────────────────────── */}
        <LabSection
          title={
            <div className="flex gap-1.5 items-center">
              <span>4. Calendario Embebido</span>
              <Sparkles className="w-3.5 h-3.5 text-amber-500 fill-amber-500/20" />
            </div>
          }
          description="Visualización inline para selección directa en panel o vista."
        >
          <DatePicker
            inline
            value={inlineDate}
            onChange={setInlineDate}
          />
        </LabSection>
      </div>
    </div>
  );
}
