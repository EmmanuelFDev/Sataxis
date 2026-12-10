import { Calendar } from '@/components/ui/calendar';
import { Popover, PopoverContent, PopoverTrigger } from '@/components/ui/popover';
import { TimePicker } from '@/components/ui/TimePicker';
import { cn } from '@/lib/utils';
import type { Locale } from 'date-fns';
import { addDays, endOfMonth, format, startOfMonth, subDays } from 'date-fns';
import { es } from 'date-fns/locale';
import { Calendar as CalendarIcon, Check, X } from 'lucide-react';
import * as React from 'react';
import type { DateRange } from 'react-day-picker';
import { Label } from './label';

/* ─── Shortcut Types & Defaults ────────────────────────────────── */

export interface DatePickerShortcut<T = Date> {
    label: string;
    getValue: () => T;
}

export const DEFAULT_SINGLE_SHORTCUTS: DatePickerShortcut<Date>[] = [
    { label: 'Hoy', getValue: () => new Date() },
    { label: 'Mañana', getValue: () => addDays(new Date(), 1) },
    { label: '+7 días', getValue: () => addDays(new Date(), 7) },
];

export const DEFAULT_RANGE_SHORTCUTS: DatePickerShortcut<DateRange>[] = [
    { label: 'Últimos 7d', getValue: () => ({ from: subDays(new Date(), 7), to: new Date() }) },
    { label: 'Este mes', getValue: () => ({ from: startOfMonth(new Date()), to: endOfMonth(new Date()) }) },
    { label: 'Próx. 30d', getValue: () => ({ from: new Date(), to: addDays(new Date(), 30) }) },
];

/* ─── Unified DatePicker Props ─────────────────────────────────── */

interface BaseDatePickerProps {
    id?: string;
    placeholder?: string;
    disabled?: boolean;
    clearable?: boolean;
    formatPattern?: string;
    locale?: Locale;
    className?: string;
    align?: 'start' | 'center' | 'end';
    inline?: boolean;
    showSelectedSummary?: boolean;
    size?: 'sm' | 'md' | 'lg' | 'full';
    error?: boolean | string;
}

export type SingleDatePickerProps = BaseDatePickerProps & {
    mode?: 'single';
    value?: Date;
    onChange?: (date: Date | undefined) => void;
    shortcuts?: boolean | DatePickerShortcut<Date>[];
    /** Fecha mínima seleccionable (inclusive). Las fechas anteriores quedan deshabilitadas en el calendario. */
    fromDate?: Date;
    /** Fecha máxima seleccionable (inclusive). Las fechas posteriores quedan deshabilitadas en el calendario. */
    toDate?: Date;
};

export type RangeDatePickerProps = BaseDatePickerProps & {
    mode: 'range';
    value?: DateRange;
    onChange?: (range: DateRange | undefined) => void;
    shortcuts?: boolean | DatePickerShortcut<DateRange>[];
    numberOfMonths?: number;
};

export type DatePickerProps = SingleDatePickerProps | RangeDatePickerProps;

/* ─── Unified DatePicker Component ─────────────────────────────── */

export function DatePicker(props: DatePickerProps) {
    const {
        id,
        placeholder,
        disabled = false,
        clearable = true,
        formatPattern = 'PPP',
        locale = es,
        className,
        align = 'start',
        inline = false,
        showSelectedSummary = true,
        size,
        error,
    } = props;

    const [open, setOpen] = React.useState(false);

    const isRange = props.mode === 'range';

    // Shortcuts resolution
    const shortcutList = React.useMemo(() => {
        if (!props.shortcuts) return [];
        if (Array.isArray(props.shortcuts)) return props.shortcuts;
        return isRange ? DEFAULT_RANGE_SHORTCUTS : DEFAULT_SINGLE_SHORTCUTS;
    }, [props.shortcuts, isRange]);

    // Formatted Label
    const formattedLabel = React.useMemo(() => {
        if (isRange) {
            const range = props.value;
            if (!range?.from) return null;
            if (!range.to) return format(range.from, 'PPP', { locale });
            return `${format(range.from, 'd MMM yyyy', { locale })} – ${format(range.to, 'd MMM yyyy', { locale })}`;
        }
        const single = (props as SingleDatePickerProps).value;
        if (!single) return null;
        return format(single, formatPattern, { locale });
    }, [isRange, props, formatPattern, locale]);

    const hasValue = isRange
        ? Boolean((props as RangeDatePickerProps).value?.from)
        : Boolean((props as SingleDatePickerProps).value);

    const defaultPlaceholder = isRange ? 'Seleccionar rango' : 'Seleccionar fecha';

    const handleClear = (e: React.MouseEvent) => {
        e.stopPropagation();
        if (isRange) {
            (props as RangeDatePickerProps).onChange?.(undefined);
        } else {
            (props as SingleDatePickerProps).onChange?.(undefined);
        }
    };

    const handleShortcutSelect = (val: Date | DateRange) => {
        if (isRange) {
            (props as RangeDatePickerProps).onChange?.(val as DateRange);
        } else {
            (props as SingleDatePickerProps).onChange?.(val as Date);
            setOpen(false);
        }
    };

    /* ─── Shortcut Header ────────────────────────────────────────── */
    const shortcutHeader = shortcutList.length > 0 && (
        <div className="p-2 border-b border-soft flex items-center justify-between gap-1 bg-slate-50/50">
            <span className="text-[11px] font-medium text-secondary-color px-1">
                {isRange ? 'Rangos' : 'Atajos rápidos'}
            </span>
            <div className="flex items-center gap-1">
                {shortcutList.map((sc) => (
                    <button
                        key={sc.label}
                        type="button"
                        onClick={() => handleShortcutSelect(sc.getValue())}
                        className="text-[11px] px-2 py-0.5 rounded-md  text-slate-700 font-medium transition-colors cursor-pointer"
                    >
                        {sc.label}
                    </button>
                ))}
            </div>
        </div>
    );

    /* ─── Calendar Element ────────────────────────────────────────── */
    const effectiveSize = size || (inline ? 'lg' : 'md');

    const singleProps = props as SingleDatePickerProps;
    const fromDate = !isRange ? singleProps.fromDate : undefined;
    const toDate = !isRange ? singleProps.toDate : undefined;

    const isDateDisabled = (fromDate || toDate)
        ? (day: Date) => {
            if (fromDate) {
                const from = new Date(fromDate);
                from.setHours(0, 0, 0, 0);
                if (day < from) return true;
            }
            if (toDate) {
                const to = new Date(toDate);
                to.setHours(23, 59, 59, 999);
                if (day > to) return true;
            }
            return false;
        }
        : undefined;

    const calendarElement = isRange ? (
        <Calendar
            mode="range"
            selected={(props as RangeDatePickerProps).value}
            onSelect={(range) => (props as RangeDatePickerProps).onChange?.(range)}
            numberOfMonths={(props as RangeDatePickerProps).numberOfMonths || 1}
            locale={locale}
            defaultMonth={(props as RangeDatePickerProps).value?.from || new Date()}
            size={effectiveSize}
            className={inline ? 'w-full p-0' : undefined}
        />
    ) : (
        <Calendar
            mode="single"
            selected={singleProps.value}
            onSelect={(date) => {
                singleProps.onChange?.(date);
                if (date && !inline) setOpen(false);
            }}
            locale={locale}
            defaultMonth={singleProps.value || fromDate || new Date()}
            disabled={isDateDisabled}
            size={effectiveSize}
            className={inline ? 'w-full p-0' : undefined}
        />
    );

    /* ─── Inline Mode ────────────────────────────────────────────── */
    if (inline) {
        const singleValue = (props as SingleDatePickerProps).value;
        const rangeValue = (props as RangeDatePickerProps).value;

        return (
            <div
                className={cn(
                    'flex flex-col bg-white rounded-xl border border-soft p-3 shadow-2xs w-full overflow-hidden',
                    className
                )}
            >
                {shortcutHeader}
                {calendarElement}
                {showSelectedSummary && hasValue && (
                    <div className="w-full pt-2.5 mt-2.5 border-t border-soft flex items-center justify-between text-xs text-secondary-color px-2">
                        <span>Seleccionado:</span>
                        <span className="font-semibold text-primary-color flex items-center gap-1">
                            <Check className="w-3.5 h-3.5 text-emerald-600" />
                            {isRange && rangeValue?.from ? (
                                rangeValue.to ? (
                                    `${format(rangeValue.from, 'd MMM yyyy', { locale })} – ${format(rangeValue.to, 'd MMM yyyy', { locale })}`
                                ) : (
                                    format(rangeValue.from, 'd MMMM yyyy', { locale })
                                )
                            ) : singleValue ? (
                                format(singleValue, 'EEEE, d MMMM yyyy', { locale })
                            ) : null}
                        </span>
                    </div>
                )}
            </div>
        );
    }

    /* ─── Popover Mode ───────────────────────────────────────────── */
    return (
        <Popover open={open} onOpenChange={setOpen}>
            <PopoverTrigger asChild>
                <button
                    id={id}
                    type="button"
                    disabled={disabled}
                    aria-invalid={Boolean(error) || undefined}
                    className={cn(
                        'w-full justify-between text-left font-normal h-9 px-3 bg-white border border-solid rounded-md focus:outline-none focus:ring-1 focus:ring-slate-400 transition-colors flex items-center shadow-2xs cursor-pointer disabled:cursor-not-allowed disabled:opacity-60',
                        !hasValue && 'text-placeholder-color',
                        Boolean(error)
                            ? '!border-red-500 focus:!border-red-500 focus:!ring-red-500/20'
                            : 'border-input-border-soft',
                        className
                    )}
                >
                    <span className="flex items-center gap-2 truncate text-sm text-primary-color">
                        <CalendarIcon className="w-4 h-4 text-secondary-color shrink-0" />
                        {formattedLabel ? (
                            <span>{formattedLabel}</span>
                        ) : (
                            <span className="text-placeholder-color">{placeholder || defaultPlaceholder}</span>
                        )}
                    </span>
                    {clearable && hasValue && !disabled && (
                        <span
                            role="button"
                            tabIndex={0}
                            onClick={handleClear}
                            className="p-0.5 rounded-full hover:bg-slate-200 text-secondary-color"
                            title="Limpiar"
                        >
                            <X className="w-3.5 h-3.5" />
                        </span>
                    )}
                </button>
            </PopoverTrigger>
            <PopoverContent
                className="w-auto p-0 z-[99999] bg-white border border-soft shadow-xl rounded-xl overflow-hidden"
                align={align}
            >
                {shortcutHeader}
                {calendarElement}
            </PopoverContent>
        </Popover>
    );
}

/* ─── DateRangePicker Alias (for explicit naming) ──────────────── */

export function DateRangePicker(props: Omit<RangeDatePickerProps, 'mode'>) {
    return <DatePicker mode="range" {...props} />;
}

/* ─── DateTimePicker ───────────────────────────────────────────── */

export interface DateTimePickerProps {
    timeStep?: number;
    date?: Date;
    onDateChange?: (date: Date | undefined) => void;
    time?: string;
    onTimeChange?: (time: string) => void;
    datePlaceholder?: string;
    disabled?: boolean;
    clearable?: boolean;
    className?: string;
    locale?: Locale;
    error?: boolean | string;
    required?: boolean;
    /** Fecha mínima seleccionable (inclusive). Las fechas anteriores se deshabilitan en el calendario. */
    fromDate?: Date;
    /** Fecha máxima seleccionable (inclusive). Las fechas posteriores se deshabilitan en el calendario. */
    toDate?: Date;
    dateLabel?: string;
    label?: string;
    timeLabel?: string;
}

export function DateTimePicker({
    timeStep,
    date,
    onDateChange,
    time = '',
    onTimeChange,
    datePlaceholder = 'Elegir fecha',
    disabled = false,
    clearable = true,
    className,
    locale = es,
    required = false,
    error,
    fromDate,
    toDate,
    dateLabel,
    label,
    timeLabel = 'Hora',
}: DateTimePickerProps) {
    const effectiveDateLabel = dateLabel ?? label ?? 'Fecha';
    return (
        <div className={cn('grid grid-cols-2 gap-2 w-full', className)}>
            <div className="flex flex-col gap-1">
                <Label required={required} >{effectiveDateLabel}</Label>
                <DatePicker
                    value={date}
                    onChange={onDateChange}
                    placeholder={datePlaceholder}
                    formatPattern="d MMM yyyy"
                    disabled={disabled}
                    clearable={clearable}
                    locale={locale}
                    error={error}
                    fromDate={fromDate}
                    toDate={toDate}
                />
            </div>

            <div className="flex flex-col gap-1">
                <Label>{timeLabel}</Label>
                <TimePicker
                    step={timeStep}
                    value={time}
                    disabled={disabled}
                    onChange={onTimeChange}
                    error={error}
                />
            </div>
        </div>
    );
}

/* ─── Demo export ──────────────────────────────────────────────── */

export function DatePickerDemo() {
    const [date, setDate] = React.useState<Date | undefined>(new Date());
    return <DatePicker value={date} onChange={setDate} shortcuts />;
}
