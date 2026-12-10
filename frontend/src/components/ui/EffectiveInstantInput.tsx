import { useId } from 'react';
import { CalendarClock, Clock3 } from 'lucide-react';
import { cn } from '@/lib/utils';
import { RadioGroup, RadioGroupItem } from './radio-group';
import { InstantPicker } from './InstantPicker';

interface EffectiveInstantInputProps {
  value: string;
  onChange: (value: string) => void;
  useCurrentTime: boolean;
  onUseCurrentTimeChange: (value: boolean) => void;
  label?: string;
  disabled?: boolean;
  currentTimeDisabled?: boolean;
  currentTimeUnavailableReason?: string;
  error?: string;
}

/** Conserva la intención Ahora; sólo la modalidad programada captura un instante. */
export function EffectiveInstantInput({ value, onChange, useCurrentTime, onUseCurrentTimeChange,
  label = 'Cuándo aplicar el cambio', disabled = false, currentTimeDisabled = false,
  currentTimeUnavailableReason, error }: EffectiveInstantInputProps) {
  const id = useId();
  const modes = [
    { value: 'now', title: 'Ahora', description: 'Al aplicarse la solicitud', icon: Clock3, disabled: currentTimeDisabled },
    { value: 'scheduled', title: 'Programar', description: 'En una fecha y hora elegidas', icon: CalendarClock, disabled: false },
  ] as const;
  const selected = useCurrentTime ? 'now' : 'scheduled';
  return <fieldset className="flex min-w-0 flex-col gap-3" disabled={disabled}
    aria-describedby={error ? `${id}-error` : `${id}-description`}>
    <legend className="mb-2 text-sm font-semibold text-primary-color">{label}</legend>
    <RadioGroup value={selected} disabled={disabled} aria-label={label}
      className="grid grid-cols-1 gap-2 sm:grid-cols-2"
      onValueChange={mode => {
        if (mode !== 'now' && mode !== 'scheduled') return;
        if (mode === 'scheduled' && !value) onChange(new Date(Math.ceil((Date.now() + 5 * 60_000) / 1000) * 1000).toISOString());
        onUseCurrentTimeChange(mode === 'now');
      }}>
      {modes.map(mode => {
        const Icon = mode.icon;
        const inactive = disabled || mode.disabled;
        return <label key={mode.value} htmlFor={`${id}-${mode.value}`}
          className={cn('flex min-w-0 items-start gap-3 rounded-xl border p-3 transition-colors focus-within:ring-2 focus-within:ring-ring/40',
            selected === mode.value ? 'border-primary bg-muted' : 'border-border-color bg-background',
            inactive ? 'cursor-default opacity-50' : 'cursor-pointer hover:bg-muted/30')}>
          <RadioGroupItem id={`${id}-${mode.value}`} value={mode.value} disabled={inactive} className="mt-0.5"
            aria-labelledby={`${id}-${mode.value}-title`} aria-describedby={`${id}-${mode.value}-description`} />
          <span className="flex min-w-0 flex-1 flex-col gap-1">
            <span className="flex items-center gap-2 text-sm font-medium text-primary-color" id={`${id}-${mode.value}-title`}>
              <Icon className="size-4 shrink-0 text-secondary-color" aria-hidden="true" />{mode.title}
            </span>
            <span className="text-xs leading-5 text-secondary-color" id={`${id}-${mode.value}-description`}>{mode.description}</span>
          </span>
        </label>;
      })}
    </RadioGroup>
    {useCurrentTime ? <div className="rounded-lg border border-soft bg-muted/20 px-3 py-2.5" id={`${id}-description`}>
      <p className="text-sm text-primary-color">Se usará la fecha y hora en que se aplique la solicitud.</p>
      <p className="mt-1 text-xs leading-5 text-secondary-color">La opción sigue siendo Ahora aunque dejes este formulario abierto. Se mantienen las aprobaciones necesarias.</p>
    </div> : <div className="flex flex-col gap-2">
      <InstantPicker value={value} onChange={onChange} required disabled={disabled} error={Boolean(error)} />
      <p id={`${id}-description`} className="text-xs leading-5 text-secondary-color">{currentTimeDisabled && currentTimeUnavailableReason
        ? currentTimeUnavailableReason : 'Elegí un instante futuro. La fecha y hora se muestran en la zona horaria del sistema.'}</p>
    </div>}
    {error && <p id={`${id}-error`} role="alert" className="text-sm text-destructive">{error}</p>}
  </fieldset>;
}
