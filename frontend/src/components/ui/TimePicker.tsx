import { cn } from '@/lib/utils';
import { Clock, X } from 'lucide-react';
import * as React from 'react';

export interface TimePickerProps extends Omit<React.InputHTMLAttributes<HTMLInputElement>, 'onChange' | 'value' | 'format' | 'type'> {
  value?: string;
  onChange?: (time: string) => void;
  clearable?: boolean;
  className?: string;
  error?: boolean | string;
  step?: number | string;
}

type TimeSection = 'hour' | 'minute' | 'second';

const pad = (n: number) => n.toString().padStart(2, '0');

export const TimePicker = React.forwardRef<HTMLInputElement, TimePickerProps>(
  (
    {
      value = '',
      onChange,
      clearable = false,
      disabled = false,
      error,
      className,
      step,
      ...props
    },
    forwardedRef
  ) => {
    const inputRef = React.useRef<HTMLInputElement>(null);
    React.useImperativeHandle(forwardedRef, () => inputRef.current as HTMLInputElement);

    const withSeconds = React.useMemo(() => {
      if (step !== undefined && Number(step) <= 1) return true;
      if (value && value.split(':').length === 3) return true;
      return false;
    }, [step, value]);

    // Parsear valor canónico 24h
    const parsed = React.useMemo(() => {
      if (!value) return { h: 0, m: 0, s: 0, hasValue: false };
      const parts = value.trim().split(':');
      const h = Number.parseInt(parts[0], 10);
      const m = Number.parseInt(parts[1], 10);
      const s = parts[2] !== undefined ? Number.parseInt(parts[2], 10) : 0;
      return {
        h: Number.isFinite(h) && h >= 0 && h <= 23 ? h : 0,
        m: Number.isFinite(m) && m >= 0 && m <= 59 ? m : 0,
        s: Number.isFinite(s) && s >= 0 && s <= 59 ? s : 0,
        hasValue: true,
      };
    }, [value]);

    const [activeSection, setActiveSection] = React.useState<TimeSection>('hour');
    const [digitBuffer, setDigitBuffer] = React.useState<string>('');

    // Generar string para el display
    const formattedText = React.useMemo(() => {
      if (!parsed.hasValue && !value) return '';
      const { h, m, s } = parsed;
      return withSeconds ? `${pad(h)}:${pad(m)}:${pad(s)}` : `${pad(h)}:${pad(m)}`;
    }, [parsed, value, withSeconds]);

    const sections = React.useMemo<TimeSection[]>(
      () => (withSeconds ? ['hour', 'minute', 'second'] : ['hour', 'minute']),
      [withSeconds]
    );

    // Rangos de selección para cada sección
    const sectionRanges = React.useMemo(() => {
      return {
        hour: { start: 0, end: 2 },
        minute: { start: 3, end: 5 },
        second: withSeconds ? { start: 6, end: 8 } : null,
      };
    }, [withSeconds]);

    // Restaurar la selección visual sin cambiar la sección ni el ingreso pendiente.
    const restoreSectionSelection = React.useCallback(
      (section: TimeSection) => {
        const range = sectionRanges[section];
        if (range && inputRef.current) {
          inputRef.current.setSelectionRange(range.start, range.end);
        }
      },
      [sectionRanges]
    );

    const selectSection = React.useCallback(
      (section: TimeSection) => {
        setActiveSection(section);
        setDigitBuffer('');
        restoreSectionSelection(section);
      },
      [restoreSectionSelection]
    );

    // Asegurar que la selección visual se mantenga activa incluso tras re-renders de React
    React.useLayoutEffect(() => {
      if (document.activeElement === inputRef.current && inputRef.current) {
        const range = sectionRanges[activeSection];
        if (range) {
          inputRef.current.setSelectionRange(range.start, range.end);
        }
      }
    }, [activeSection, formattedText, sectionRanges]);

    // Emitir nuevo valor 24h
    const commitTime = React.useCallback(
      (newH24: number, newM: number, newS: number) => {
        const h = (newH24 + 24) % 24;
        const m = (newM + 60) % 60;
        const s = (newS + 60) % 60;
        const formatted24 = withSeconds ? `${pad(h)}:${pad(m)}:${pad(s)}` : `${pad(h)}:${pad(m)}`;
        onChange?.(formatted24);
      },
      [withSeconds, onChange]
    );

    // Sumar o restar (+1 / -1) en la sección actual
    const adjustCurrentSection = React.useCallback(
      (delta: number) => {
        const curH = parsed.h;
        const curM = parsed.m;
        const curS = parsed.s;

        switch (activeSection) {
          case 'hour': {
            commitTime(curH + delta, curM, curS);
            break;
          }
          case 'minute': {
            commitTime(curH, curM + delta, curS);
            break;
          }
          case 'second': {
            if (withSeconds) {
              commitTime(curH, curM, curS + delta);
            }
            break;
          }
        }
      },
      [parsed, activeSection, withSeconds, commitTime]
    );

    // Avanzar a la siguiente sección (para auto-avance al escribir)
    const advanceNextSection = React.useCallback(() => {
      if (activeSection === 'hour') {
        selectSection('minute');
      } else if (activeSection === 'minute' && withSeconds) {
        selectSection('second');
      } else {
        setDigitBuffer('');
      }
    }, [activeSection, withSeconds, selectSection]);

    // Navegar con flecha derecha (cíclica)
    const handleArrowRight = React.useCallback(() => {
      const idx = sections.indexOf(activeSection);
      const nextIdx = (idx + 1) % sections.length;
      selectSection(sections[nextIdx]);
    }, [sections, activeSection, selectSection]);

    // Navegar con flecha izquierda (cíclica)
    const handleArrowLeft = React.useCallback(() => {
      const idx = sections.indexOf(activeSection);
      const prevIdx = (idx - 1 + sections.length) % sections.length;
      selectSection(sections[prevIdx]);
    }, [sections, activeSection, selectSection]);

    // Manejo de pulsación de teclas
    const handleKeyDown = (e: React.KeyboardEvent<HTMLInputElement>) => {
      if (disabled) return;

      // Flecha Arriba: sumar (+1) en la sección actual
      if (e.key === 'ArrowUp') {
        e.preventDefault();
        adjustCurrentSection(1);
        return;
      }

      // Flecha Abajo: restar (-1) en la sección actual
      if (e.key === 'ArrowDown') {
        e.preventDefault();
        adjustCurrentSection(-1);
        return;
      }

      // Flecha Derecha: navegar a la siguiente sección
      if (e.key === 'ArrowRight') {
        e.preventDefault();
        handleArrowRight();
        return;
      }

      // Flecha Izquierda: navegar a la sección anterior
      if (e.key === 'ArrowLeft') {
        e.preventDefault();
        handleArrowLeft();
        return;
      }

      // Dos puntos ':' avanza a la siguiente sección
      if (e.key === ':') {
        e.preventDefault();
        advanceNextSection();
        return;
      }

      // Tabulador para navegar entre secciones
      if (e.key === 'Tab') {
        if (!e.shiftKey) {
          if (activeSection === 'hour') {
            e.preventDefault();
            selectSection('minute');
            return;
          }
          if (activeSection === 'minute' && withSeconds) {
            e.preventDefault();
            selectSection('second');
            return;
          }
        } else {
          if (activeSection === 'second') {
            e.preventDefault();
            selectSection('minute');
            return;
          }
          if (activeSection === 'minute') {
            e.preventDefault();
            selectSection('hour');
            return;
          }
        }
      }

      // Ingreso numérico directo
      if (/^\d$/.test(e.key)) {
        e.preventDefault();
        const digit = Number.parseInt(e.key, 10);
        const curH = parsed.h;
        const curM = parsed.m;
        const curS = parsed.s;

        if (activeSection === 'hour') {
          if (!digitBuffer) {
            if (digit >= 3) {
              // Si escribe 3..9, en 24h es 03..09 y pasa inmediatamente a minutos
              commitTime(digit, curM, curS);
              selectSection('minute');
            } else {
              setDigitBuffer(e.key);
              commitTime(digit, curM, curS);
            }
          } else {
            // Ya ingresó primer dígito (0, 1 ó 2): completa la hora de 2 dígitos y avanza a minutos
            const fullH = Number.parseInt(`${digitBuffer}${digit}`, 10);
            const validH = fullH <= 23 ? fullH : digit;
            commitTime(validH, curM, curS);
            selectSection('minute');
          }
          return;
        }

        if (activeSection === 'minute') {
          if (!digitBuffer) {
            if (digit >= 6) {
              // Si escribe 6..9, en minutos es 06..09 y pasa a segundos (si existen)
              commitTime(curH, digit, curS);
              if (withSeconds) {
                selectSection('second');
              } else {
                setDigitBuffer('');
              }
            } else {
              setDigitBuffer(e.key);
              commitTime(curH, digit, curS);
            }
          } else {
            // Ya ingresó primer dígito (0..5): completa los minutos de 2 dígitos y avanza a segundos
            const fullM = Number.parseInt(`${digitBuffer}${digit}`, 10);
            const validM = fullM <= 59 ? fullM : digit;
            commitTime(curH, validM, curS);
            if (withSeconds) {
              selectSection('second');
            } else {
              setDigitBuffer('');
            }
          }
          return;
        }

        if (activeSection === 'second' && withSeconds) {
          if (!digitBuffer) {
            if (digit >= 6) {
              commitTime(curH, curM, digit);
              setDigitBuffer('');
            } else {
              setDigitBuffer(e.key);
              commitTime(curH, curM, digit);
            }
          } else {
            // Ya ingresó primer dígito (0..5): completa los segundos de 2 dígitos y permanece en segundos
            const fullS = Number.parseInt(`${digitBuffer}${digit}`, 10);
            const validS = fullS <= 59 ? fullS : digit;
            commitTime(curH, curM, validS);
            setDigitBuffer('');
          }
          return;
        }
      }

      // Backspace o Delete para reiniciar la sección o retroceder
      if (e.key === 'Backspace' || e.key === 'Delete') {
        e.preventDefault();
        if (digitBuffer) {
          setDigitBuffer('');
          if (activeSection === 'hour') {
            commitTime(0, parsed.m, parsed.s);
          } else if (activeSection === 'minute') {
            commitTime(parsed.h, 0, parsed.s);
          } else if (activeSection === 'second') {
            commitTime(parsed.h, parsed.m, 0);
          }
          return;
        }

        // Si el buffer estaba vacío y la sección actual ya es 0, retroceder de sección con Backspace
        if (e.key === 'Backspace') {
          if (activeSection === 'second') {
            if (parsed.s !== 0) {
              commitTime(parsed.h, parsed.m, 0);
            } else {
              selectSection('minute');
            }
            return;
          }
          if (activeSection === 'minute') {
            if (parsed.m !== 0) {
              commitTime(parsed.h, 0, parsed.s);
            } else {
              selectSection('hour');
            }
            return;
          }
          if (activeSection === 'hour') {
            commitTime(0, parsed.m, parsed.s);
            return;
          }
        }

        // Delete resetea a 0 la sección actual
        if (activeSection === 'hour') {
          commitTime(0, parsed.m, parsed.s);
        } else if (activeSection === 'minute') {
          commitTime(parsed.h, 0, parsed.s);
        } else if (activeSection === 'second') {
          commitTime(parsed.h, parsed.m, 0);
        }
      }
    };

    // Detectar clic del mouse y seleccionar la sección correspondiente
    const handleSectionClick = () => {
      const input = inputRef.current;
      if (!input) return;
      const pos = input.selectionStart ?? 0;

      if (pos <= 2) {
        selectSection('hour');
      } else if (pos >= 3 && pos <= 5) {
        selectSection('minute');
      } else if (pos >= 6) {
        if (withSeconds) {
          selectSection('second');
        } else {
          selectSection('minute');
        }
      } else {
        selectSection('hour');
      }
    };

    const handleFocus = () => {
      selectSection('hour');
    };

    const handleClear = (e: React.MouseEvent) => {
      e.stopPropagation();
      setActiveSection('hour');
      setDigitBuffer('');
      onChange?.('');
    };

    const hasError = Boolean(error);
    const hasTimeValue = Boolean(value && parsed.hasValue);
    const placeholder = props.placeholder ?? (withSeconds ? 'HH:mm:ss (24h)' : 'HH:mm (24h)');

    return (
      <div className="relative flex items-center w-full">
        <input
          {...props}
          ref={inputRef}
          type="text"
          value={formattedText}
          readOnly
          disabled={disabled}
          placeholder={placeholder}
          onFocus={handleFocus}
          onMouseUp={handleSectionClick}
          onClick={handleSectionClick}
          onKeyDown={handleKeyDown}
          className={cn(
            'w-full h-9 pl-3 pr-9 rounded-md border border-solid bg-white text-sm font-mono outline-none hover:border-slate-400 focus:border-slate-400 focus:ring-1 focus:ring-slate-400 transition-colors shadow-2xs disabled:cursor-not-allowed disabled:opacity-60 cursor-pointer select-none placeholder:text-placeholder-color',
            hasTimeValue ? 'text-primary-color' : 'text-placeholder-color',
            hasError
              ? '!border-red-500 focus:!border-red-500 focus:!ring-red-500/20'
              : 'border-input-border-soft',
            className
          )}
        />

        <div className="absolute right-2 flex items-center gap-1.5 text-secondary-color pointer-events-none">
          {clearable && value && !disabled && (
            <button
              type="button"
              onClick={handleClear}
              className="p-0.5 rounded-full hover:bg-slate-200 text-secondary-color cursor-pointer pointer-events-auto transition-colors"
              title="Limpiar horario"
            >
              <X className="w-3.5 h-3.5" />
            </button>
          )}
          <Clock className="w-4 h-4 opacity-50" />
        </div>
      </div>
    );
  }
);

TimePicker.displayName = 'TimePicker';
