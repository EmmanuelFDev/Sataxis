import Button from '@/components/ui/AxisButton/Button';
import { Textarea } from '@/components/ui/textarea';
import { InlineCallout } from '@/shared/ui/InlineCallout';
import { Check, Clock, ShieldCheck } from 'lucide-react';
import { useEffect, useRef, useState, type ReactNode } from 'react';

type DialogKind = 'confirm' | 'alert' | 'prompt' | 'choice' | 'choiceWithReason';
type DialogRequest = {
  id: number;
  kind: DialogKind;
  title: string;
  message: ReactNode;
  confirmLabel: string;
  cancelLabel: string;
  tone: 'primary' | 'danger';
  defaultValue?: string;
  inputLabel?: string;
  inputOptional?: boolean;
  placeholder?: string;
  requiredMessage?: string;
  maxLength?: number;
  inputHint?: string;
  onValueChange?: (value: string) => void;
  choices?: readonly { value: string; label: string }[];
  defaultReason?: string;
  resolve: (value: any) => void;
};

let sequence = 0;
const subscribers = new Set<(request: DialogRequest) => void>();

function enqueue(request: Omit<DialogRequest, 'id'>) {
  const complete = { ...request, id: ++sequence };
  subscribers.forEach(subscriber => subscriber(complete));
}

export function sataxisConfirm(message: ReactNode, options: { title?: string; confirmLabel?: string; cancelLabel?: string; tone?: 'primary' | 'danger' } = {}) {
  return new Promise<boolean>(resolve => enqueue({
    kind: 'confirm', title: options.title ?? 'Confirmar operación', message,
    confirmLabel: options.confirmLabel ?? 'Confirmar', cancelLabel: options.cancelLabel ?? 'Cancelar',
    tone: options.tone ?? 'primary', resolve
  }));
}

export function sataxisAlert(message: ReactNode, options: { title?: string; confirmLabel?: string; tone?: 'primary' | 'danger' } = {}) {
  return new Promise<void>(resolve => enqueue({
    kind: 'alert', title: options.title ?? 'SATAxis', message,
    confirmLabel: options.confirmLabel ?? 'Aceptar', cancelLabel: '', tone: options.tone ?? 'primary',
    resolve: () => resolve()
  }));
}

export function sataxisChoose<T extends string>(message: ReactNode, title: string, choices: readonly { value: T; label: string }[]) {
  return new Promise<T | null>(resolve => enqueue({
    kind: 'choice', title, message, confirmLabel: 'Continuar', cancelLabel: 'Volver', tone: 'primary', choices, resolve,
  }));
}

export function sataxisChooseWithReason<T extends string>(message: ReactNode, title: string,
  choices: readonly { value: T; label: string }[], options: {
    reason?: string; reasonMode?: 'Hidden' | 'Optional' | 'Required'; onReasonChange?: (value: string) => void;
  } = {}) {
  return new Promise<{ choice: T; reason: string } | null>(resolve => enqueue({
    kind: 'choiceWithReason', title, message, choices, confirmLabel: 'Guardar', cancelLabel: 'Seguir editando',
    tone: 'primary', defaultReason: options.reason ?? '',
    inputLabel: options.reasonMode && options.reasonMode !== 'Hidden' ? 'Motivo' : undefined,
    inputOptional: options.reasonMode === 'Optional',
    requiredMessage: options.reasonMode === 'Required' ? 'Debe indicar un motivo.' : undefined,
    maxLength: 4000, onValueChange: options.onReasonChange, resolve,
  }));
}

export function sataxisPrompt(message: ReactNode, defaultValue = '', options: {
  title?: string;
  confirmLabel?: string;
  cancelLabel?: string;
  inputLabel?: string;
  inputOptional?: boolean;
  placeholder?: string;
  required?: boolean;
  requiredMessage?: string;
  maxLength?: number;
  tone?: 'primary' | 'danger';
  inputHint?: string;
  onValueChange?: (value: string) => void;
} = {}) {
  const requiredMessage = options.requiredMessage ?? (options.required ? 'Este campo es obligatorio.' : undefined);
  return new Promise<string | null>(resolve => enqueue({
    kind: 'prompt', title: options.title ?? 'Ingresar información', message,
    confirmLabel: options.confirmLabel ?? 'Continuar', cancelLabel: options.cancelLabel ?? 'Cancelar',
    tone: options.tone ?? 'primary', defaultValue,
    inputLabel: options.inputLabel,
    inputOptional: options.inputOptional,
    placeholder: options.placeholder,
    requiredMessage,
    maxLength: options.maxLength,
    inputHint: options.inputHint,
    onValueChange: options.onValueChange,
    resolve
  }));
}

interface ParsedAccountSummaryGroup {
  key: string;
  isReturn: boolean;
  connectorName: string;
  technicalConnectionName: string | null;
  actionKind: 'create' | 'auto' | 'reuse' | 'defer' | 'other';
  actionLabel: string;
  accountName: string | null;
  applications: string[];
}

function parseAccountResolutionAction(raw: string): {
  actionKind: ParsedAccountSummaryGroup['actionKind'];
  actionLabel: string;
  accountName: string | null;
} {
  if (raw.startsWith('Crear Cuenta manualmente:')) {
    return { actionKind: 'create', actionLabel: 'Crear cuenta nueva', accountName: raw.slice('Crear Cuenta manualmente:'.length).trim() };
  }
  if (raw.startsWith('Crear Cuenta según la regla del Conector:')) {
    return { actionKind: 'auto', actionLabel: 'Crear automáticamente', accountName: raw.slice('Crear Cuenta según la regla del Conector:'.length).trim() };
  }
  if (raw.startsWith('Reutilizar Cuenta existente:')) {
    return { actionKind: 'reuse', actionLabel: 'Usar cuenta existente', accountName: raw.slice('Reutilizar Cuenta existente:'.length).trim() };
  }
  if (raw === 'Diferir la resolución') {
    return { actionKind: 'defer', actionLabel: 'Resolver después (tarea pendiente)', accountName: null };
  }
  return { actionKind: 'other', actionLabel: raw, accountName: null };
}

function LogicalAccountSummarySection({ section }: { section: string }) {
  const lines = section.split('\n').map((line) => line.trim()).filter(Boolean);
  const bodyLines = lines.slice(1);
  const footerNote = bodyLines.length > 0 && bodyLines[bodyLines.length - 1].startsWith('La creación o vinculación')
    ? bodyLines.pop()!
    : null;

  const groups = new Map<string, ParsedAccountSummaryGroup>();
  for (const line of bodyLines) {
    const parts = line.split(' · ').map((part) => part.trim()).filter(Boolean);
    if (parts.length < 3) continue;
    let cursor = 0;
    let isReturn = false;
    if (parts[cursor] === 'Retorno') {
      isReturn = true;
      cursor += 1;
    }
    const applicationName = parts[cursor++] ?? '';
    const connectorName = parts[cursor++] ?? '';
    let technicalConnectionName: string | null = null;
    if (parts[cursor]?.startsWith('Conexión Técnica:')) {
      technicalConnectionName = parts[cursor].slice('Conexión Técnica:'.length).trim();
      cursor += 1;
    }
    const rawResolution = parts.slice(cursor).join(' · ');
    const parsedAction = parseAccountResolutionAction(rawResolution);
    const groupKey = `${isReturn ? 'R' : 'S'}::${connectorName}::${technicalConnectionName ?? ''}::${rawResolution}`;
    const existing = groups.get(groupKey);
    if (existing) {
      if (applicationName && !existing.applications.includes(applicationName)) {
        existing.applications.push(applicationName);
      }
    } else {
      groups.set(groupKey, {
        key: groupKey,
        isReturn,
        connectorName,
        technicalConnectionName:
          technicalConnectionName && technicalConnectionName !== connectorName
            ? technicalConnectionName
            : null,
        ...parsedAction,
        applications: applicationName ? [applicationName] : [],
      });
    }
  }

  const items = Array.from(groups.values());
  if (items.length === 0) {
    return (
      <p className="m-0 whitespace-pre-wrap text-sm font-normal leading-relaxed text-secondary-color">
        {section}
      </p>
    );
  }

  return (
    <div className="flex flex-col gap-2">
      <div className="overflow-hidden rounded-xl border border-soft bg-white">
        <div className="border-b border-soft bg-gray-50/70 px-3 py-2 text-xs font-semibold text-primary-color">
          Cuentas para los accesos
        </div>
        <div className="divide-y divide-slate-100">
          {items.map((item) => (
            <div key={item.key} className="flex flex-col gap-1.5 px-3 py-2.5">
              <div className="flex flex-wrap items-center justify-between gap-2">
                <div className="min-w-0">
                  <span className="text-xs font-semibold text-primary-color">
                    {item.connectorName}
                  </span>
                  {item.isReturn && (
                    <span className="ml-1.5 rounded bg-slate-100 px-1.5 py-0.5 text-[11px] font-medium text-secondary-color">
                      Retorno
                    </span>
                  )}
                  {item.technicalConnectionName && (
                    <span className="block text-[11px] text-secondary-color">
                      Conexión técnica: {item.technicalConnectionName}
                    </span>
                  )}
                </div>
              </div>

              <div className="flex flex-wrap items-center gap-1.5 text-xs text-secondary-color">
                {item.actionKind === 'defer' ? (
                  <Clock className="size-3.5 shrink-0 text-slate-500" aria-hidden="true" />
                ) : (
                  <Check className="size-3.5 shrink-0 text-slate-700" aria-hidden="true" />
                )}
                <span className="font-medium text-primary-color">{item.actionLabel}</span>
                {item.accountName && (
                  <code className="rounded border border-soft bg-slate-100 px-1.5 py-0.5 font-mono text-xs text-primary-color">
                    {item.accountName}
                  </code>
                )}
              </div>

              {item.applications.length > 0 && (
                <div className="flex flex-wrap items-center gap-1 pt-0.5">
                  {item.applications.map((app) => (
                    <span
                      key={app}
                      className="rounded-md border border-soft bg-slate-50 px-1.5 py-0.5 text-[11px] font-medium text-secondary-color"
                    >
                      {app}
                    </span>
                  ))}
                </div>
              )}
            </div>
          ))}
        </div>
      </div>
      {footerNote && (
        <p className="m-0 text-xs leading-relaxed text-secondary-color">{footerNote}</p>
      )}
    </div>
  );
}

function DialogMessageContent({ message }: { message: string }) {
  const sections = message.split(/\n\n+/).map(s => s.trim()).filter(Boolean);

  if (sections.length <= 1 && !message.includes('Nivel 1') && !message.includes('nivel configurado') && !message.includes('responsabilidades') && !message.startsWith('Resolución de Cuentas receptoras')) {
    return (
      <p className="m-0 max-h-[60vh] whitespace-pre-wrap break-words text-sm font-normal leading-relaxed text-secondary-color select-text">
        {message}
      </p>
    );
  }

  return (
    <div className="flex flex-col gap-2.5 select-text text-sm">
      {sections.map((section, idx) => {
        if (section.startsWith('Resolución de Cuentas receptoras')) {
          return <LogicalAccountSummarySection key={idx} section={section} />;
        }

        // Bloque de aprobación
        if (
          section.startsWith('Requiere aprobación') ||
          section.includes('Requiere aprobación:') ||
          section.includes('nivel configurado') ||
          section.includes('Nivel 1') ||
          section.includes('Circuito de aprobación')
        ) {
          return (
            <div key={idx} className="flex items-center gap-2 rounded-md border border-soft background-muted/50 px-2.5 py-1.5 text-xs text-secondary-color">
              <ShieldCheck className="size-3.5 shrink-0 text-secondary-color" aria-hidden="true" />
              <span>{section}</span>
            </div>
          );
        }

        // Bloque de advertencia o impacto
        if (
          section.startsWith('⚠') ||
          section.includes('responsabilidades o designaciones') ||
          section.includes('quedar sin un aprobador') ||
          section.includes('desactivará el Usuario') ||
          section.includes('eliminará el Usuario')
        ) {
          return (
            <InlineCallout key={idx} tone="warning" size="sm">
              <p className="m-0 leading-relaxed whitespace-pre-line">{section.replace(/^⚠\s*/, '')}</p>
            </InlineCallout>
          );
        }

        // Pregunta o texto principal
        if (idx === 0 && section.startsWith('¿')) {
          return (
            <p key={idx} className="m-0 text-sm font-medium leading-relaxed text-primary-color">
              {section}
            </p>
          );
        }

        // Párrafo estándar
        return (
          <p key={idx} className="m-0 text-sm font-normal leading-relaxed text-secondary-color whitespace-pre-wrap">
            {section}
          </p>
        );
      })}
    </div>
  );
}

export function SataxisDialogHost() {
  const [queue, setQueue] = useState<DialogRequest[]>([]);
  const current = queue[0] ?? null;
  const [draft, setDraft] = useState<{ dialogId: number; value: string }>();
  const [reasonDraft, setReasonDraft] = useState<{ dialogId: number; value: string }>();
  const value = current && draft?.dialogId === current.id ? draft.value : current?.defaultValue ?? '';
  const reasonValue = current && reasonDraft?.dialogId === current.id ? reasonDraft.value : current?.defaultReason ?? '';
  const [validationError, setValidationError] = useState('');
  const dialogRef = useRef<HTMLDivElement>(null);

  useEffect(() => {
    const subscriber = (request: DialogRequest) => setQueue(previous => [...previous, request]);
    subscribers.add(subscriber);
    return () => { subscribers.delete(subscriber); };
  }, []);

  useEffect(() => {
    setValidationError('');
  }, [current?.id]);

  function finish(result: boolean | string | null) {
    current?.resolve(result);
    setQueue(previous => previous.slice(1));
  }

  function confirmCurrent() {
    if (current?.kind === 'choiceWithReason') {
      if (!current.choices?.some(choice => choice.value === value)) return;
      if (current.requiredMessage && !reasonValue.trim()) { setValidationError(current.requiredMessage); return; }
      finishChoice(value, reasonValue.trim());
      return;
    }
    if (current?.kind === 'choice') {
      if (current.choices?.some(choice => choice.value === value)) finish(value);
      return;
    }
    if (current?.kind === 'prompt') {
      const trimmedValue = value.trim();
      if (current.requiredMessage && !trimmedValue) {
        setValidationError(current.requiredMessage);
        return;
      }
      finish(trimmedValue);
      return;
    }
    finish(true);
  }

  function finishChoice(choice: string, reason: string) {
    current?.resolve({ choice, reason });
    setQueue(previous => previous.slice(1));
  }

  // Foco inicial en el contenedor modal al abrir para capturar eventos y permitir que Tab enfoque secuencialmente
  useEffect(() => {
    if (!current) return;

    const setInitialFocus = () => {
      if (!dialogRef.current) return;
      if (current.kind === 'prompt') {
        const input = dialogRef.current.querySelector('textarea, input') as HTMLElement | null;
        input?.focus();
      } else {
        dialogRef.current.focus();
      }
    };

    const frameId = requestAnimationFrame(setInitialFocus);
    const timerId = setTimeout(setInitialFocus, 50);

    function handleKeyDown(event: KeyboardEvent) {
      if (event.key === 'Escape') {
        event.preventDefault();
        event.stopPropagation();
        event.stopImmediatePropagation?.();
        // Regla de negocio: Presionar ESC cierra el diálogo de confirmación aplicando
        // la primera opción por defecto ("cancelar acción / seguir editando" => false / null)
        if (current?.kind !== 'alert') {
          finish(current.kind === 'confirm' ? false : null);
        }
        return;
      }

      if (event.key === 'Tab' && dialogRef.current) {
        const focusables = Array.from(
          dialogRef.current.querySelectorAll<HTMLElement>(
            'button, [href], input, select, textarea, [tabindex]:not([tabindex="-1"])'
          )
        ).filter(el => !el.hasAttribute('disabled'));

        if (focusables.length === 0) return;

        const firstElement = focusables[0];
        const lastElement = focusables[focusables.length - 1];

        // Si el foco está en el contenedor del diálogo o fuera de él, el 1er Tab enfoca el primer botón
        if (
          document.activeElement === dialogRef.current ||
          !dialogRef.current.contains(document.activeElement)
        ) {
          event.preventDefault();
          if (event.shiftKey) {
            lastElement.focus();
          } else {
            firstElement.focus();
          }
          return;
        }

        if (event.shiftKey) {
          if (document.activeElement === firstElement) {
            event.preventDefault();
            lastElement.focus();
          }
        } else {
          if (document.activeElement === lastElement) {
            event.preventDefault();
            firstElement.focus();
          }
        }
      }
    }

    // useCapture = true asegura que el diálogo global capture la tecla Escape y Tab antes que cualquier componente de fondo
    window.addEventListener('keydown', handleKeyDown, true);
    return () => {
      cancelAnimationFrame(frameId);
      clearTimeout(timerId);
      window.removeEventListener('keydown', handleKeyDown, true);
    };
  }, [current?.id, current?.kind]);

  if (!current) return null;

  return (
    <div
      className="fixed inset-0 z-[9999] flex items-center justify-center p-4 bg-black/50 backdrop-blur-xs animate-in fade-in-0 duration-150"
      role="presentation"
      onMouseDown={() => current.kind !== 'alert' && finish(current.kind === 'confirm' ? false : null)}
    >
      <section
        ref={dialogRef}
        tabIndex={-1}
        className="sataxisGlobalDialog z-[10000] flex max-h-full w-full max-w-[500px] flex-col overflow-hidden rounded-xl border border-soft bg-background shadow-xl outline-none"
        role="dialog"
        aria-modal="true"
        aria-labelledby={`sataxis-dialog-${current.id}`}
        onMouseDown={event => event.stopPropagation()}
      >
        <div className="shrink-0 border-b border-soft px-4 pb-3 pt-3">
          <h3 id={`sataxis-dialog-${current.id}`} className="m-0 text-base font-semibold text-primary-color">
            {current.title}
          </h3>
        </div>
        <div className="flex min-h-0 flex-col gap-3 overflow-y-auto px-4 py-3">
          {current.message ? (
            typeof current.message === 'string' ? (
              <DialogMessageContent message={current.message} />
            ) : (
              <div className="flex flex-col gap-2.5 select-text">
                {current.message}
              </div>
            )
          ) : null}
          {(current.kind === 'prompt' || current.kind === 'choiceWithReason' && current.inputLabel) && (
            <div className="flex flex-col gap-1.5">
              <label className="flex flex-col gap-1.5 w-full">
                <span className="text-sm font-semibold text-primary-color">
                  {current.inputLabel ?? 'Detalle'}
                  {current.inputOptional ? (
                    <span className="ml-1 font-normal text-secondary-color">(opcional)</span>
                  ) : null}
                  {current.requiredMessage ? (
                    <span className="ml-1 text-rose-500 font-bold" title="Campo obligatorio">*</span>
                  ) : null}
                </span>
                <Textarea
                  autoFocus
                  aria-label={`${current.inputLabel ?? 'Detalle'}${current.inputOptional ? ' (opcional)' : ''}`}
                  required={Boolean(current.requiredMessage)}
                  rows={3}
                  maxLength={current.maxLength}
                  value={current.kind === 'choiceWithReason' ? reasonValue : value}
                  placeholder={current.placeholder}
                  error={validationError}
                  onChange={event => {
                    if (current.kind === 'choiceWithReason') setReasonDraft({ dialogId: current.id, value: event.target.value });
                    else setDraft({ dialogId: current.id, value: event.target.value });
                    current.onValueChange?.(event.target.value);
                    if (validationError) setValidationError('');
                  }}
                />
                {current.inputHint ? <small className="text-xs text-secondary-color">{current.inputHint}</small> : null}
                {validationError ? <small className="text-xs text-rose-600 font-normal">{validationError}</small> : null}
              </label>
            </div>
          )}
          {(current.kind === 'choice' || current.kind === 'choiceWithReason') && (
            <label className="flex flex-col gap-1.5 text-sm text-primary-color">
              Acción
              <select value={value} className="rounded-md border border-input-border-soft background-muted p-2"
                onChange={event => setDraft({ dialogId: current.id, value: event.target.value })}>
                <option value="">Seleccionar una opción</option>
                {current.choices?.map(choice => <option key={choice.value} value={choice.value}>{choice.label}</option>)}
              </select>
            </label>
          )}
        </div>
        <div className="flex shrink-0 items-center justify-end gap-2 pt-0 p-3">
          {current.kind !== 'alert' && (
            <Button
              variant="ghost"
              size="sm"
              type="button"
              onClick={() => finish(current.kind === 'confirm' ? false : null)}
            >
              {current.cancelLabel}
            </Button>
          )}
          <Button
            type="button"
            size="sm"
            disabled={((current.kind === 'choice' || current.kind === 'choiceWithReason') && !value.trim())
              || current.kind === 'prompt' && Boolean(current.requiredMessage) && !value.trim()}
            variant={current.tone === 'danger' ? 'error' : 'primary'}
            onClick={confirmCurrent}
          >
            {current.confirmLabel}
          </Button>
        </div>
      </section>
    </div>
  );
}
