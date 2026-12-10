import { useMemo, useState } from 'react';
import Button from '@/components/ui/AxisButton/Button';
import { useActionExecutionPolicy } from '@/features/access-approval-policy/hooks/useActionExecutionPolicy';
import type { LogicalAccountRequirementPreview } from '@/shared/governed-operations/approvalPreview';
import type { LogicalAccountRequirementDecision } from '@/shared/governed-operations/logicalAccountRequirement';
import { useUnsavedChangesGuard } from '@/shared/hooks/useUnsavedChangesGuard';
import { ActionModalLayout, type ActionModalStepView } from '@/shared/ui/Modal/ActionModalLayout';
import { Pill } from '@/shared/ui/Pill/Pill';
import { LogicalAccountProgressiveStepper } from './LogicalAccountProgressiveStepper';
import { LogicalAccountOutcomeLine, LogicalAccountReviewControls } from './LogicalAccountReviewControls';
import {
  buildLogicalAccountDecisions,
  createInitialReviewState,
  groupLogicalAccountRows,
  hasAnyManualSelection,
  hasReviewStateChanges,
  isEntryResolved,
  isGroupResolved,
  rowKey,
  shouldShowNameIssue,
  statusPillLabel,
  type LogicalAccountConnectorGroup,
  type LogicalAccountEntryState,
  type LogicalAccountReviewState,
  type ManualAccountInlineDraft,
} from './logicalAccountReviewModel';

export { LogicalAccountReviewButton } from './LogicalAccountReviewButton';

export interface FormalLogicalAccountStepOptions {
  rows: LogicalAccountRequirementPreview[] | null;
  previous: LogicalAccountRequirementDecision[];
  complete: (decisions: LogicalAccountRequirementDecision[] | null) => void;
  /** Etiqueta del Paso 1 para mostrar el stepper progresivo dentro del modal contenedor. Si se omite, se muestra sin stepper (modo standalone). */
  step1Label?: string;
  subtitle?: string;
  allowDeferred?: boolean;
  confirmLabel?: string;
  submitting?: boolean;
  submitDecisions?: (decisions: LogicalAccountRequirementDecision[]) => Promise<boolean>;
}

export interface FormalLogicalAccountReviewProps {
  rows: LogicalAccountRequirementPreview[];
  previous: LogicalAccountRequirementDecision[];
  complete: (decisions: LogicalAccountRequirementDecision[] | null) => void;
  step1Label?: string;
  subtitle?: string;
  allowDeferred?: boolean;
  confirmLabel?: string;
  submitting?: boolean;
  submitDecisions?: (decisions: LogicalAccountRequirementDecision[]) => Promise<boolean>;
}

interface SessionSnapshot {
  key: string;
  initial: LogicalAccountReviewState;
  current: LogicalAccountReviewState;
  collapsed: Record<string, boolean>;
}

function buildRowsSessionKey(
  rows: LogicalAccountRequirementPreview[] | null,
  previous: LogicalAccountRequirementDecision[],
): string | null {
  if (!rows) return null;
  const rowsKey = rows.map((r) => `${r.applicationId}:${r.connectorId}:${r.isReturn}:${r.previewVersion}`).join('|');
  const prevKey = previous.map((d) => `${d.applicationId}:${d.connectorId}:${d.isReturn}:${d.mode}`).join('|');
  return `${rowsKey}::${prevKey}`;
}

function clearOtherMainAccounts(
  state: LogicalAccountReviewState,
  targetGroupId: string,
  targetRowKey?: string,
): LogicalAccountReviewState {
  const nextGroupChoices: Record<string, LogicalAccountEntryState> = {};
  for (const [id, entry] of Object.entries(state.groupChoices)) {
    nextGroupChoices[id] = id === targetGroupId
      ? entry
      : { ...entry, manual: { ...entry.manual, isMainAccount: false } };
  }
  const nextRowChoices: Record<string, LogicalAccountEntryState> = {};
  for (const [key, entry] of Object.entries(state.rowChoices)) {
    nextRowChoices[key] = targetRowKey && key === targetRowKey
      ? entry
      : { ...entry, manual: { ...entry.manual, isMainAccount: false } };
  }
  return { ...state, groupChoices: nextGroupChoices, rowChoices: nextRowChoices };
}

export function useFormalLogicalAccountStepView({
  rows,
  previous,
  complete,
  step1Label,
  subtitle = 'Definí qué cuenta recibirá los accesos en cada conector.',
  allowDeferred = true,
  confirmLabel = 'Continuar',
  submitting = false,
  submitDecisions,
}: FormalLogicalAccountStepOptions): ActionModalStepView | null {
  const groups = useMemo<LogicalAccountConnectorGroup[]>(
    () => (rows ? groupLogicalAccountRows(rows) : []),
    [rows],
  );
  const sessionKey = useMemo(() => buildRowsSessionKey(rows, previous), [rows, previous]);

  const [session, setSession] = useState<SessionSnapshot | null>(() => {
    if (!sessionKey) return null;
    const initial = createInitialReviewState(groups, previous, allowDeferred);
    return { key: sessionKey, initial, current: initial, collapsed: {} };
  });

  if (sessionKey === null && session !== null) {
    setSession(null);
  } else if (sessionKey !== null && session?.key !== sessionKey) {
    const initial = createInitialReviewState(groups, previous, allowDeferred);
    setSession({ key: sessionKey, initial, current: initial, collapsed: {} });
  }

  const activeSession = sessionKey !== null && session?.key === sessionKey ? session : null;
  const needsManualPolicy = Boolean(activeSession && hasAnyManualSelection(groups, activeSession.current));
  const accountPolicy = useActionExecutionPolicy({
    entityType: 'Account',
    operationType: 'Create',
    enabled: Boolean(rows?.length),
  });

  const dirty = Boolean(
    activeSession && hasReviewStateChanges(groups, activeSession.current, activeSession.initial),
  );
  const guard = useUnsavedChangesGuard(dirty, false, {
    registerBeforeClose: false,
    blockStateChanges: true,
  });

  if (!rows || !activeSession) return null;

  const { current, collapsed } = activeSession;
  const reasonMode = accountPolicy.operationReasonMode;
  const policyReady = accountPolicy.isReady;

  const updateCurrent = (updater: (prev: LogicalAccountReviewState) => LogicalAccountReviewState) => {
    setSession((prev) => (prev ? { ...prev, current: updater(prev.current) } : prev));
  };

  const updateGroupEntry = (groupId: string, patch: Partial<LogicalAccountEntryState>) => {
    updateCurrent((prev) => ({
      ...prev,
      groupChoices: {
        ...prev.groupChoices,
        [groupId]: { ...prev.groupChoices[groupId], ...patch },
      },
    }));
  };

  const updateGroupManual = (groupId: string, patch: Partial<ManualAccountInlineDraft>) => {
    updateCurrent((prev) => {
      const base = patch.isMainAccount ? clearOtherMainAccounts(prev, groupId) : prev;
      const currentEntry = base.groupChoices[groupId];
      return {
        ...base,
        groupChoices: {
          ...base.groupChoices,
          [groupId]: {
            ...currentEntry,
            manual: { ...currentEntry.manual, ...patch },
          },
        },
      };
    });
  };

  const updateRowEntry = (key: string, patch: Partial<LogicalAccountEntryState>) => {
    updateCurrent((prev) => ({
      ...prev,
      rowChoices: {
        ...prev.rowChoices,
        [key]: { ...prev.rowChoices[key], ...patch },
      },
    }));
  };

  const updateRowManual = (groupId: string, key: string, patch: Partial<ManualAccountInlineDraft>) => {
    updateCurrent((prev) => {
      const base = patch.isMainAccount ? clearOtherMainAccounts(prev, groupId, key) : prev;
      const currentEntry = base.rowChoices[key];
      return {
        ...base,
        rowChoices: {
          ...base.rowChoices,
          [key]: {
            ...currentEntry,
            manual: { ...currentEntry.manual, ...patch },
          },
        },
      };
    });
  };

  const toggleSplit = (group: LogicalAccountConnectorGroup) => {
    updateCurrent((prev) => {
      const nextSplit = !prev.splitByApp[group.id];
      const nextRowChoices = { ...prev.rowChoices };
      const nextGroupChoices = { ...prev.groupChoices };

      if (nextSplit) {
        const groupChoice = prev.groupChoices[group.id];
        group.rows.forEach((row, index) => {
          nextRowChoices[rowKey(row)] = {
            ...groupChoice,
            assignedUserId: groupChoice.assignedUserId || row.suggestedAssignee?.id || '',
            manual: {
              ...groupChoice.manual,
              isMainAccount: index === 0 ? groupChoice.manual.isMainAccount : false,
            },
          };
        });
      } else {
        const firstRowChoice = prev.rowChoices[rowKey(group.rows[0])];
        if (firstRowChoice) {
          nextGroupChoices[group.id] = {
            ...firstRowChoice,
            manual: { ...firstRowChoice.manual },
          };
        }
      }

      return {
        ...prev,
        splitByApp: { ...prev.splitByApp, [group.id]: nextSplit },
        rowChoices: nextRowChoices,
        groupChoices: nextGroupChoices,
      };
    });
  };

  const toggleCollapse = (groupId: string) => {
    setSession((prev) => (prev
      ? { ...prev, collapsed: { ...prev.collapsed, [groupId]: !prev.collapsed[groupId] } }
      : prev));
  };

  const close = () => {
    if (submitting) return;
    void guard.discardThen(() => complete(null));
  };

  const actionableGroups = groups.filter((group) => group.representative.status !== 'UnavailableDestination');
  const resolvedCount = actionableGroups.filter((group) =>
    isGroupResolved(group, current, reasonMode, policyReady)).length;
  const allResolved = actionableGroups.every((group) =>
    isGroupResolved(group, current, reasonMode, policyReady));
  const blockedByPolicy = needsManualPolicy && !policyReady;

  const submit = async () => {
    if (!allResolved || blockedByPolicy || submitting) return;
    const decisions = buildLogicalAccountDecisions(groups, current);
    if (submitDecisions) {
      const saved = await submitDecisions(decisions);
      if (!saved) return;
    }
    guard.markSaved();
    complete(decisions);
  };

  const titleNode = (
    <div className="flex flex-wrap items-center gap-2">
      <h3 className="text-base font-semibold text-primary-color">Cuentas para los accesos</h3>
      {actionableGroups.length > 1 && (
        <span className="rounded-full border border-soft bg-slate-50 px-2 py-0.5 text-xs font-medium text-secondary-color">
          {resolvedCount} de {actionableGroups.length}
        </span>
      )}
    </div>
  );

  const headerContent = step1Label ? (
    <LogicalAccountProgressiveStepper step1Label={step1Label} onBackToStep1={close} />
  ) : undefined;

  const body = (
    <div className="flex flex-col gap-3.5">
      {groups.map((group) => {
        const rep = group.representative;
        const resolved = isGroupResolved(group, current, reasonMode, policyReady);
        const pill = statusPillLabel(rep, resolved);
        const isSplit = Boolean(current.splitByApp[group.id]);
        const canCollapse = groups.length > 1 && resolved && rep.status !== 'UnavailableDestination';
        const isCollapsed = canCollapse && Boolean(collapsed[group.id]);
        const showTechnicalConnection = Boolean(
          group.technicalConnectionName && group.technicalConnectionName !== group.connectorName,
        );
        const appNames = group.rows.map((row) => row.applicationName);
        const groupScopeLabel = `${group.isReturn ? 'Retorno · ' : ''}${group.rows.length === 1 ? `${group.rows[0].applicationName} / ` : ''
          }${group.connectorName}`;

        return (
          <section
            key={group.id}
            aria-label={groupScopeLabel}
            className="min-w-0 overflow-hidden rounded-xl border border-soft bg-white"
          >
            {/* Encabezado del Conector */}
            <div
              className={`flex flex-wrap items-start justify-between gap-2 bg-gray-50/70 px-4 py-3 ${isCollapsed ? '' : 'border-b border-soft'
                }`}
            >
              <div className="min-w-0 flex-1 space-y-1.5">
                <div className="flex flex-wrap items-center gap-2">
                  <span className="text-xs text-secondary-color">Conector</span>
                  <h4 className="break-words text-sm font-semibold text-primary-color">
                    {group.connectorName}
                  </h4>
                  {group.isReturn && (
                    <Pill variant="slate" size="xs">
                      Retorno
                    </Pill>
                  )}
                </div>

                {showTechnicalConnection && (
                  <p className="text-xs text-secondary-color">
                    Conexión técnica: {group.technicalConnectionName}
                  </p>
                )}

                <div className="flex flex-wrap items-center gap-1.5">
                  <span className="text-xs text-secondary-color">Accesos de:</span>
                  {group.rows.map((row) => (
                    <span
                      key={rowKey(row)}
                      className="rounded-md border border-soft bg-white px-2 py-0.5 text-xs font-medium text-primary-color"
                    >
                      {row.applicationName}
                    </span>
                  ))}
                </div>
              </div>

              <div className="flex shrink-0 items-center gap-2.5">
                <Pill variant="slate" size="xs" showIcon glowColor={pill.glow}>
                  {pill.label}
                </Pill>
                {group.rows.length > 1 && !isCollapsed && rep.status !== 'UnavailableDestination' && (
                  <button
                    type="button"
                    onClick={() => toggleSplit(group)}
                    className="text-xs text-secondary-color underline underline-offset-2 hover:text-primary-color"
                  >
                    {isSplit ? `Unificar las ${group.rows.length}` : 'Separar por app'}
                  </button>
                )}
                {canCollapse && (
                  <button
                    type="button"
                    onClick={() => toggleCollapse(group.id)}
                    className="text-xs text-secondary-color underline underline-offset-2 hover:text-primary-color"
                  >
                    {isCollapsed ? 'Cambiar' : 'Contraer'}
                  </button>
                )}
              </div>
            </div>

            {/* Contenido de la tarjeta */}
            {isCollapsed ? (
              <div className="px-4 py-2.5">
                {isSplit ? (
                  <div className="flex flex-col gap-1.5">
                    {group.rows.map((row) => (
                      <div key={rowKey(row)} className="flex flex-wrap items-center gap-2">
                        <span className="text-xs font-medium text-primary-color">{row.applicationName}:</span>
                        <LogicalAccountOutcomeLine
                          row={row}
                          targetApplicationNames={[row.applicationName]}
                          entry={current.rowChoices[rowKey(row)]}
                        />
                      </div>
                    ))}
                  </div>
                ) : (
                  <LogicalAccountOutcomeLine
                    row={rep}
                    targetApplicationNames={appNames}
                    entry={current.groupChoices[group.id]}
                  />
                )}
              </div>
            ) : (
              <div className="flex flex-col gap-3 p-4">
                {shouldShowNameIssue(rep) && (
                  <p className="text-xs leading-5 text-secondary-color">{rep.nameIssue}</p>
                )}

                {rep.status === 'UnavailableDestination' ? (
                  <p className="text-xs text-secondary-color">
                    Esta conexión técnica requiere revisión antes de asignar una cuenta receptora.
                  </p>
                ) : !isSplit ? (
                  <LogicalAccountReviewControls
                    row={rep}
                    targetApplicationNames={appNames}
                    scopeLabel={groupScopeLabel}
                    entry={current.groupChoices[group.id]}
                    accountPolicy={accountPolicy}
                    allowDeferred={allowDeferred}
                    disabled={submitting}
                    onChange={(patch) => updateGroupEntry(group.id, patch)}
                    onManualChange={(patch) => updateGroupManual(group.id, patch)}
                  />
                ) : (
                  <div className="flex flex-col gap-3">
                    {group.rows.map((row) => {
                      const key = rowKey(row);
                      const entry = current.rowChoices[key];
                      const rowResolved = isEntryResolved(row, entry, reasonMode, policyReady);
                      const rowPill = statusPillLabel(row, rowResolved);
                      const rowScopeLabel = `${row.isReturn ? 'Retorno · ' : ''}${row.applicationName} / ${row.connectorName}`;

                      return (
                        <div key={key} className="flex flex-col gap-3 rounded-lg border border-soft p-3.5">
                          <div className="flex flex-wrap items-center justify-between gap-2 border-b border-soft pb-2">
                            <span className="text-xs font-semibold text-primary-color">
                              {row.applicationName}
                            </span>
                            <Pill variant="slate" size="xs" showIcon glowColor={rowPill.glow}>
                              {rowPill.label}
                            </Pill>
                          </div>
                          {shouldShowNameIssue(row) && (
                            <p className="text-xs leading-5 text-secondary-color">{row.nameIssue}</p>
                          )}
                          <LogicalAccountReviewControls
                            row={row}
                            targetApplicationNames={[row.applicationName]}
                            scopeLabel={rowScopeLabel}
                            entry={entry}
                            accountPolicy={accountPolicy}
                            allowDeferred={allowDeferred}
                            disabled={submitting}
                            onChange={(patch) => updateRowEntry(key, patch)}
                            onManualChange={(patch) => updateRowManual(group.id, key, patch)}
                          />
                        </div>
                      );
                    })}
                  </div>
                )}
              </div>
            )}
          </section>
        );
      })}
    </div>
  );

  const footer = (
    <div className="flex w-full items-center justify-between gap-2">
      <Button type="button" variant="ghost" size="sm" onClick={close} disabled={submitting}>
        Volver
      </Button>
      <Button type="button" size="sm" onClick={() => void submit()} disabled={!allResolved || blockedByPolicy || submitting}>
        {confirmLabel}
      </Button>
    </div>
  );

  return {
    title: titleNode,
    ariaLabel: 'Cuentas para los accesos',
    subtitle,
    headerContent,
    children: body,
    footer,
    onClose: close,
    modalWidth: 'compact',
    modalHeight: 'auto',
    modalMinHeight: 420,
  };
}

export function FormalLogicalAccountReview({
  rows,
  previous,
  complete,
  step1Label,
  subtitle,
  allowDeferred,
  confirmLabel,
  submitting,
  submitDecisions,
}: FormalLogicalAccountReviewProps) {
  const stepView = useFormalLogicalAccountStepView({
    rows,
    previous,
    complete,
    step1Label,
    subtitle,
    allowDeferred,
    confirmLabel,
    submitting,
    submitDecisions,
  });

  if (!stepView) return null;

  return (
    <ActionModalLayout
      open
      onClose={stepView.onClose ?? (() => complete(null))}
      title={stepView.title}
      ariaLabel={stepView.ariaLabel}
      subtitle={stepView.subtitle}
      headerContent={stepView.headerContent}
      modalWidth={stepView.modalWidth}
      modalHeight={stepView.modalHeight}
      modalMinHeight={stepView.modalMinHeight}
      footer={stepView.footer}
    >
      {stepView.children}
    </ActionModalLayout>
  );
}
