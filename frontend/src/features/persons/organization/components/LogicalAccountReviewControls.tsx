import { useId, useState } from 'react';
import { Check, Clock } from 'lucide-react';
import { Input } from '@/components/ui/input';
import { Textarea } from '@/components/ui/textarea';
import type { ActionExecutionPolicyResolution } from '@/features/access-approval-policy/hooks/useActionExecutionPolicy';
import { LogicalAccountRecipientUserSelect } from '@/features/access-deviations/components/LogicalAccountRecipientUserSelect';
import type { LogicalAccountRequirementPreview } from '@/shared/governed-operations/approvalPreview';
import { OperationReasonField } from '@/shared/governed-operations/OperationReasonField';
import { FormGrid, FormItem } from '@/shared/ui/FormLayout';
import { Switch } from '@/shared/ui/Switch';
import { cn } from '@/lib/utils';
import {
  formatCandidateName,
  logicalAccountChoiceModes,
  type LogicalAccountChoiceMode,
  type LogicalAccountEntryState,
  type ManualAccountInlineDraft,
} from './logicalAccountReviewModel';

interface LogicalAccountReviewControlsProps {
  row: LogicalAccountRequirementPreview;
  targetApplicationNames: string[];
  scopeLabel: string;
  entry: LogicalAccountEntryState;
  accountPolicy: ActionExecutionPolicyResolution;
  disabled?: boolean;
  allowDeferred?: boolean;
  onChange: (patch: Partial<LogicalAccountEntryState>) => void;
  onManualChange: (patch: Partial<ManualAccountInlineDraft>) => void;
}

const selectClassName =
  'h-9 w-full min-w-0 rounded-md border border-soft bg-white px-3 py-0 text-xs text-primary-color outline-none focus-visible:ring-2 focus-visible:ring-[var(--input-focus-border)] disabled:opacity-50';

interface ActionOption {
  mode: Exclude<LogicalAccountChoiceMode, ''>;
  title: string;
  description: string;
}

export function LogicalAccountOutcomeLine({
  row,
  targetApplicationNames,
  entry,
}: {
  row: LogicalAccountRequirementPreview;
  targetApplicationNames: string[];
  entry: LogicalAccountEntryState;
}) {
  const scopeText = targetApplicationNames.length === 1
    ? targetApplicationNames[0]
    : `${targetApplicationNames.length} aplicaciones`;

  if (!entry.mode) {
    return (
      <div className="flex items-center gap-2 text-xs text-secondary-color">
        <span className="size-1.5 shrink-0 rounded-full bg-slate-300" aria-hidden="true" />
        <span>Elegí una acción para continuar.</span>
      </div>
    );
  }

  if (entry.mode === 'Reuse') {
    const candidate = row.candidates?.find((item) => item.accountId === entry.existingAccountId);
    if (!candidate) {
      return (
        <div className="flex items-center gap-2 text-xs text-secondary-color">
          <span className="size-1.5 shrink-0 rounded-full bg-amber-500" aria-hidden="true" />
          <span>Elegí cuál de las cuentas existentes recibirá los accesos.</span>
        </div>
      );
    }
    const displayName = formatCandidateName(candidate.username, candidate.domain);
    return (
      <div className="flex flex-wrap items-center gap-x-2 gap-y-1 text-xs text-secondary-color">
        <span className="inline-flex items-center gap-1.5 font-medium text-primary-color">
          <Check size={13} strokeWidth={2.4} className="text-slate-700" aria-hidden="true" />
          Se vinculará
        </span>
        <code className="rounded border border-soft bg-slate-100 px-1.5 py-0.5 font-mono text-xs text-primary-color">
          {displayName}
        </code>
        <span aria-hidden="true">·</span>
        <span>{scopeText}</span>
      </div>
    );
  }

  if (entry.mode === 'Automatic' && row.proposedName) {
    return (
      <div className="flex flex-wrap items-center gap-x-2 gap-y-1 text-xs text-secondary-color">
        <span className="inline-flex items-center gap-1.5 font-medium text-primary-color">
          <Check size={13} strokeWidth={2.4} className="text-slate-700" aria-hidden="true" />
          Se creará automáticamente
        </span>
        <code className="rounded border border-soft bg-slate-100 px-1.5 py-0.5 font-mono text-xs text-primary-color">
          {row.proposedName}
        </code>
        <span aria-hidden="true">·</span>
        <span>{scopeText}</span>
      </div>
    );
  }

  if (entry.mode === 'Manual') {
    const user = entry.manual.username.trim();
    if (!user) {
      return (
        <div className="flex items-center gap-2 text-xs text-secondary-color">
          <span className="size-1.5 shrink-0 rounded-full bg-amber-500" aria-hidden="true" />
          <span>Ingresá un nombre de usuario para la nueva cuenta.</span>
        </div>
      );
    }
    const fullName = formatCandidateName(user, entry.manual.domain);
    return (
      <div className="flex flex-wrap items-center gap-x-2 gap-y-1 text-xs text-secondary-color">
        <span className="inline-flex items-center gap-1.5 font-medium text-primary-color">
          <Check size={13} strokeWidth={2.4} className="text-slate-700" aria-hidden="true" />
          Se creará la cuenta
        </span>
        <code className="rounded border border-soft bg-slate-100 px-1.5 py-0.5 font-mono text-xs text-primary-color">
          {fullName}
        </code>
        {entry.manual.isMainAccount && (
          <span className="rounded bg-slate-100 px-1.5 py-0.5 text-xs font-medium text-slate-700">
            Principal
          </span>
        )}
        <span aria-hidden="true">·</span>
        <span>{scopeText}</span>
      </div>
    );
  }

  if (entry.mode === 'Deferred') {
    const assigneeText = entry.assignedUserLabel
      ?? (entry.assignedUserId && entry.assignedUserId === row.suggestedAssignee?.id ? row.suggestedAssignee.label : undefined);
    return (
      <div className="flex flex-wrap items-center gap-x-2 gap-y-1 text-xs text-secondary-color">
        <span className="inline-flex items-center gap-1.5 font-medium text-primary-color">
          <Clock size={13} className="text-slate-600" aria-hidden="true" />
          Sin crear cuenta ahora
        </span>
        <span aria-hidden="true">·</span>
        <span>
          {assigneeText ? (
            <>Tarea pendiente para <strong className="font-medium text-primary-color">{assigneeText}</strong></>
          ) : entry.assignedUserId ? (
            <>Tarea pendiente con responsable asignado</>
          ) : (
            <>Tarea pendiente (asignación automática según Gobierno)</>
          )}
        </span>
      </div>
    );
  }

  return null;
}

export function LogicalAccountReviewControls({
  row,
  targetApplicationNames,
  scopeLabel,
  entry,
  accountPolicy,
  disabled = false,
  allowDeferred = true,
  onChange,
  onManualChange,
}: LogicalAccountReviewControlsProps) {
  const [showAdvanced, setShowAdvanced] = useState(
    () => Boolean(entry.manual.isPrivileged || entry.manual.notes.trim()),
  );
  const usernameId = useId();
  const domainId = useId();
  const notesId = useId();
  const reasonId = useId();

  const candidates = row.candidates ?? [];
  const availableModes = logicalAccountChoiceModes(row, allowDeferred);
  const options: ActionOption[] = [];

  if (availableModes.includes('Reuse')) {
    const first = candidates[0];
    options.push({
      mode: 'Reuse',
      title: 'Usar cuenta existente',
      description: candidates.length === 1
        ? formatCandidateName(first.username, first.domain)
        : `${candidates.length} cuentas disponibles`,
    });
  }
  if (availableModes.includes('Automatic')) {
    options.push({
      mode: 'Automatic',
      title: `Crear ${row.proposedName}`,
      description: 'Regla automática',
    });
  }
  if (availableModes.includes('Manual')) {
    options.push({
      mode: 'Manual',
      title: 'Crear cuenta nueva',
      description: 'Definir usuario aquí',
    });
  }
  if (availableModes.includes('Deferred')) {
    options.push({
      mode: 'Deferred',
      title: 'Resolver después',
      description: 'Dejar tarea pendiente',
    });
  }

  const gridCols = options.length <= 2
    ? 'grid-cols-1 sm:grid-cols-2'
    : options.length === 3
      ? 'grid-cols-1 sm:grid-cols-3'
      : 'grid-cols-1 sm:grid-cols-2';

  const reasonMode = accountPolicy.operationReasonMode;
  const usernameTooLong = entry.manual.username.trim().length > 450;

  return (
    <div className="flex flex-col gap-3">
      {options.length > 1 && <div
        role="radiogroup"
        aria-label={`Resolución de ${scopeLabel}`}
        className={cn('grid gap-2', gridCols)}
      >
        {options.map((option) => {
          const selected = entry.mode === option.mode;
          return (
            <button
              key={option.mode}
              type="button"
              role="radio"
              aria-checked={selected}
              disabled={disabled}
              onClick={() => onChange({ mode: option.mode })}
              className={cn(
                'flex min-w-0 items-start gap-2 rounded-lg border px-3 py-2.5 text-left transition-colors',
                selected
                  ? 'border-slate-900 bg-slate-50 ring-1 ring-slate-900'
                  : 'border-soft bg-white hover:border-slate-400 hover:bg-gray-50/70',
                disabled && 'cursor-not-allowed opacity-50',
              )}
            >
              <span
                aria-hidden="true"
                className={cn(
                  'mt-0.5 flex size-3.5 shrink-0 items-center justify-center rounded-full border',
                  selected ? 'border-slate-900 bg-slate-900' : 'border-slate-400 bg-white',
                )}
              >
                {selected && <span className="size-1.5 rounded-full bg-white" />}
              </span>
              <span className="min-w-0">
                <span className="block break-words text-xs font-semibold leading-snug text-primary-color">
                  {option.title}
                </span>
                <span className="mt-0.5 block break-words text-xs leading-snug text-secondary-color">
                  {option.description}
                </span>
              </span>
            </button>
          );
        })}
      </div>}

      {/* Detalle inline según la acción elegida */}
      {entry.mode === 'Reuse' && candidates.length > 1 && (
        <div className="rounded-lg border border-soft bg-gray-50/70 p-3">
          <FormItem
            label="Cuenta a vincular"
            required
            hint="Sólo se muestran cuentas de este Conector y Conexión Técnica."
          >
            <select
              aria-label={`Cuenta existente de ${scopeLabel}`}
              value={entry.existingAccountId}
              disabled={disabled}
              className={selectClassName}
              onChange={(event) => onChange({ existingAccountId: event.target.value })}
            >
              <option value="">Elegir cuenta</option>
              {candidates.map((candidate) => (
                <option key={candidate.accountId} value={candidate.accountId}>
                  {[
                    formatCandidateName(candidate.username, candidate.domain),
                    row.connectorName,
                    row.technicalConnectionName && row.technicalConnectionName !== row.connectorName
                      ? row.technicalConnectionName
                      : null,
                  ].filter(Boolean).join(' · ')}
                </option>
              ))}
            </select>
          </FormItem>
        </div>
      )}

      {entry.mode === 'Manual' && (
        <div className="flex flex-col gap-3 rounded-lg border border-soft bg-gray-50/70 p-3.5">
          <FormGrid cols={2}>
            <FormItem label="Nombre de usuario" htmlFor={usernameId} required>
              <Input
                id={usernameId}
                disabled={disabled}
                value={entry.manual.username}
                onChange={(event) => onManualChange({ username: event.target.value })}
                placeholder="Ej.: jgarcia, BD0001..."
                className="h-9 bg-white text-xs"
              />
            </FormItem>
            <FormItem label="Dominio / ámbito" htmlFor={domainId}>
              <Input
                id={domainId}
                disabled={disabled}
                value={entry.manual.domain}
                onChange={(event) => onManualChange({ domain: event.target.value })}
                placeholder="Ej.: CORP, NOVA, SAP300..."
                className="h-9 bg-white text-xs"
              />
            </FormItem>
          </FormGrid>

          {usernameTooLong && (
            <p className="text-xs text-destructive" role="alert">
              El nombre de cuenta admite hasta 450 caracteres.
            </p>
          )}

          <div className="flex flex-wrap items-center justify-between gap-2">
            <Switch
              checked={entry.manual.isMainAccount}
              onCheckedChange={(checked) => onManualChange({ isMainAccount: checked })}
              disabled={disabled}
              label="Definir como Cuenta principal"
            />
            <button
              type="button"
              disabled={disabled}
              onClick={() => setShowAdvanced((prev) => !prev)}
              className="text-xs text-secondary-color underline underline-offset-2 hover:text-primary-color"
            >
              {showAdvanced ? 'Menos opciones' : 'Más opciones'}
            </button>
          </div>

          {showAdvanced && (
            <div className="flex flex-col gap-3 border-t border-soft pt-3">
              <Switch
                checked={entry.manual.isPrivileged}
                onCheckedChange={(checked) => onManualChange({ isPrivileged: checked })}
                disabled={disabled}
                label="Cuenta privilegiada"
                description="Cuenta con privilegios elevados o acceso sensible."
              />
              <FormItem label="Observaciones" htmlFor={notesId}>
                <Textarea
                  id={notesId}
                  disabled={disabled}
                  value={entry.manual.notes}
                  onChange={(event) => onManualChange({ notes: event.target.value })}
                  placeholder="Información adicional para quien apruebe la cuenta"
                  className="min-h-[64px] resize-y bg-white text-xs"
                />
              </FormItem>
            </div>
          )}

          {reasonMode && reasonMode !== 'Hidden' && (
            <div className="border-t border-soft pt-3">
              <OperationReasonField
                id={reasonId}
                mode={reasonMode}
                requiredByApproval={accountPolicy.operationReasonRequiredByApproval === true}
                value={entry.manual.reason}
                onChange={(reason) => onManualChange({ reason })}
                disabled={disabled}
              />
            </div>
          )}

          {accountPolicy.error && (
            <p className="text-xs text-destructive" role="alert">
              {accountPolicy.error.message}
            </p>
          )}
        </div>
      )}

      {entry.mode === 'Deferred' && (
        <div className="flex flex-col gap-2 rounded-lg border border-soft bg-gray-50/70 p-3">
          <FormItem
            label="Responsable de resolverla (opcional)"
            hint="Si queda sin asignar, SATAxis aplica las reglas y respaldos configurados en Gobierno (o la deja sin asignar para un operador habilitado)."
          >
            <LogicalAccountRecipientUserSelect
              value={entry.assignedUserId}
              label={`Responsable de ${scopeLabel}`}
              currentLabel={entry.assignedUserId === row.suggestedAssignee?.id ? row.suggestedAssignee.label : undefined}
              allowUnassigned
              onChange={(value, selectedLabel) => onChange({ assignedUserId: value, assignedUserLabel: selectedLabel })}
              disabled={disabled}
            />
          </FormItem>
        </div>
      )}

      {/* Línea de resumen sobria (sin caja verde) */}
      <div className="border-t border-soft pt-2.5">
        <LogicalAccountOutcomeLine
          row={row}
          targetApplicationNames={targetApplicationNames}
          entry={entry}
        />
      </div>
    </div>
  );
}
