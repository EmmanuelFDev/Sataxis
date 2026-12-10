import { Button } from "@/components/ui/button";
import { Pill } from '@/shared/ui/Pill/Pill';
import { GovernedOperationStatusPill } from '@/shared/ui/GovernedOperationStatusPill/GovernedOperationStatusPill';
import type { MainAccountSource } from '../domain/mainAccountTypes';
import type { EntityId } from "@/shared/entityId";
import { ActionContextMenu } from "@/shared/ui/ActionContextMenu";
import { AssignmentSectionLayout } from "@/shared/ui/AssignmentSectionLayout";
import { SelectorSearchInput } from "@/shared/ui/ItemListSelector/SelectorSearchInput";
import type { SelectionActionOption } from "@/shared/ui/SelectionActions/SelectionActions.types";
import { Edit, ExternalLink, MoreHorizontal, Plus, Power, PowerOff, Trash2 } from "lucide-react";
import { useCallback, useMemo, useState } from "react";
import { useCatalogPermissions } from '@/features/auth/useCatalogPermissions';
import { useResourcePermission } from '@/features/auth/AuthContext';
import { useHistoryEntryViewState } from '@/shared/hooks/useHistoryEntryViewState';
import type {
  AccountConnectorRow,
  ExpectedApplicationConnectorTarget,
  PersonAccountItem,
  PersonAccountRecipientItem,
} from "../domain/personAccountRecipientTypes";
import type {
  AccountEditSubmission,
  PersonAccountDraft,
  PersonAccountDraftField,
} from "../domain/accountEditorTypes";
import { usePersonAccountMutations } from "../hooks/usePersonAccountMutations";
import { usePersonAccountsTabQuery } from "../hooks/usePersonAccountsTabQuery";
import { useGovernedPersonQuery } from "../../hooks/useGovernedPersonQuery";
import { previewAccountCreationApprovals } from '../../api/identityGovernanceRepository';
import { formatPersonFullName } from "../../form/domain/personPresentation";
import { AccountDetailDrawer } from "@/features/accounts/components/AccountDetailDrawer";
import { PersonAccountAddConnectorModal } from "./PersonAccountAddConnectorModal";
import { PersonAccountEditorModal } from "./PersonAccountEditorModal";
import { PersonAssignmentList } from "../../shared/PersonAssignmentList";
import { PersonAssignmentRow } from "../../shared/PersonAssignmentRow";
import { hasActiveGovernedOperationWork } from '@/shared/governed-operations/governedOperationSchema';
import { formatAccountAssociationSummary } from '@/features/accounts/domain/accountAssociationSummary';
import { entityListNavigation, entityNavigationTarget } from '@/shared/navigation/entityListNavigation';
import { useNavigate } from 'react-router-dom';
import { DetailPanelError } from '@/shared/ui/SplitLayout/DetailPanelError';
import { normalizeSearchText } from '@/shared/utils/textSearch';
import { accountPendingOperations } from '../domain/accountOperationPresentation';

export type { AccountConnectorRow, ExpectedApplicationConnectorTarget };

export interface PersonApplicationConnectorAccountRecipientsPanelProps {
  personId?: EntityId | null;
  personName?: string;
  personEmployeeNumber?: string;
  disabled?: boolean;
  enabled?: boolean;
}

function recipientTargetKey(record: { businessApplicationId: EntityId; connectorId: EntityId }): string {
  return `${record.businessApplicationId}:${record.connectorId}`;
}

function groupConnectorTargets(targets: ExpectedApplicationConnectorTarget[]): AccountConnectorRow[] {
  const rows = new Map<string, AccountConnectorRow>();
  for (const target of targets) {
    const connectorId = String(target.connectorId ?? "");
    if (!connectorId) continue;
    const existing = rows.get(connectorId);
    if (existing) {
      existing.targets.push(target);
      continue;
    }
    rows.set(connectorId, {
      connectorId,
      connectorName: target.connectorName ?? "",
      connectorCode: target.connectorCode ?? "",
      platformId: String(target.technicalPlatformId ?? ""),
      platformName: target.technicalPlatformName ?? "",
      targets: [target],
    });
  }
  return Array.from(rows.values()).sort((left, right) =>
    left.platformName.localeCompare(right.platformName, "es", { sensitivity: "base" })
    || left.connectorName.localeCompare(right.connectorName, "es", { sensitivity: "base" })
    || left.connectorCode.localeCompare(right.connectorCode, "es", { sensitivity: "base" })
    || left.connectorId.localeCompare(right.connectorId));
}

function isActiveStatus(status?: string | null) {
  return !status || status === "Active" || status === "Activo";
}

function hasActiveRecipientOperation(item: PersonAccountRecipientItem) {
  return (item.governedOperations ?? []).some(hasActiveGovernedOperationWork)
    || (item.connectorIdentities ?? []).some(identity =>
      (identity.governedOperations ?? []).some(hasActiveGovernedOperationWork));
}

export function PersonApplicationConnectorAccountRecipientsPanel({
  personId,
  personName,
  personEmployeeNumber,
  disabled = false,
  enabled = true,
}: PersonApplicationConnectorAccountRecipientsPanelProps) {
  const navigate = useNavigate();
  const permissions = useCatalogPermissions('Account');
  const canChangeRecipients = useResourcePermission('Account.ManageRecipients');
  const canChangeConnectors = useResourcePermission('Account.UpdateConnectors') && canChangeRecipients;
  const canSelectMain = useResourcePermission('Account.UpdateMainAccount');
  const canSynchronize = useResourcePermission('Account.SynchronizeAccess');
  const canEditAccount = permissions.update || canChangeConnectors || canSelectMain;
  const canCreateAccount = permissions.create && canChangeRecipients;
  const personQuery = useGovernedPersonQuery(
    personName !== undefined && personEmployeeNumber !== undefined ? null : personId,
  );
  const resolvedPersonName = personName
    || (personQuery.data ? formatPersonFullName(personQuery.data) : undefined);
  const resolvedPersonEmployeeNumber = personEmployeeNumber
    || personQuery.data?.employeeNumber
    || undefined;

  const query = usePersonAccountsTabQuery(personId, {
    enabled: Boolean(personId && enabled),
  });
  const mutations = usePersonAccountMutations(personId);

  // Estados locales para el modal de alta/edición de cuenta
  const [accountEditorOpen, setAccountEditorOpen] = useState(false);
  const [editingAccount, setEditingAccount] = useState<PersonAccountItem | null>(null);
  const [editingMainAccount, setEditingMainAccount] = useState<MainAccountSource>();
  const [editingAccountItems, setEditingAccountItems] = useState<PersonAccountRecipientItem[]>([]);
  const [creationSnapshot, setCreationSnapshot] = useState<{
    accounts: PersonAccountItem[]; connectorRows: AccountConnectorRow[]; preparationRows: AccountConnectorRow[]; allowReuse: boolean;
  } | null>(null);
  const [preparationApplicationIds, setPreparationApplicationIds] = useState<string[] | null>(null);
  const [connectorEditorOpen, setConnectorEditorOpen] = useState(false);
  const [connectorTargetAccount, setConnectorTargetAccount] = useState<PersonAccountItem | null>(null);
  const [connectorTargetOptions, setConnectorTargetOptions] = useState<{
    expected: AccountConnectorRow[];
    preparation: AccountConnectorRow[];
  }>({ expected: [], preparation: [] });
  const [selectedConnectorIdToAdd, setSelectedConnectorIdToAdd] = useState("");
  const [connectorReason, setConnectorReason] = useState("");
  const [firstAccountConnectorId, setFirstAccountConnectorId] = useState("");
  const [replicateAccounts, setReplicateAccounts] = useState(false);
  const [accountConnectorDecisions, setAccountConnectorDecisions] = useState<
    Record<string, { action: "Create" | "UseFirst" | "UseExisting" | "Omit"; accountId: string }>
  >({});
  const [inlineAccountDraft, setInlineAccountDraft] = useState<PersonAccountDraft>({
    username: "",
    source: "",
    domain: "",
    isPrivileged: false,
    notes: "",
  });

  const updateInlineAccount = useCallback(<Field extends PersonAccountDraftField>(
    field: Field,
    value: PersonAccountDraft[Field],
  ) => {
    setInlineAccountDraft((prev) => ({ ...prev, [field]: value }));
  }, []);

  const updateAccountConnectorDecision = useCallback(
    (connectorId: string, decision: { action: "Create" | "UseFirst" | "UseExisting" | "Omit"; accountId: string }) => {
      setAccountConnectorDecisions((prev) => (
        replicateAccounts
          ? { ...prev, [connectorId]: decision }
          : { [connectorId]: decision }
      ));
    },
    [replicateAccounts],
  );

  const visibleAccounts = accountEditorOpen && !editingAccount && creationSnapshot ? creationSnapshot.accounts : query.accounts;
  const visibleApplicationConnectorAccountRecipients = query.recipients;
  const accountGroups = query.accountGroups;

  const [searchQuery, setSearchQuery] = useState("");
  const isSearching = Boolean(searchQuery.trim());

  const filteredAccountGroups = useMemo(() => {
    const q = normalizeSearchText(searchQuery);
    if (!q) return accountGroups;
    return accountGroups.filter((group) => {
      const name = normalizeSearchText(group.accountName);
      const platform = normalizeSearchText(group.platformName);
      const status = normalizeSearchText(group.status);
      const connectors = normalizeSearchText(group.items
        .map((item) => `${item.applicationName} ${item.connectorName} ${item.status}`)
        .join(" "));
      return name.includes(q) || platform.includes(q) || status.includes(q) || connectors.includes(q);
    });
  }, [accountGroups, searchQuery]);

  const availableExpectedTargets = useMemo<ExpectedApplicationConnectorTarget[]>(() => {
    const coveredTargetKeys = new Set(
      visibleApplicationConnectorAccountRecipients
        .filter((item) => isActiveStatus(item.status) || item.status === "Retiring")
        .map(recipientTargetKey),
    );
    return query.expectedAccess
      .filter((target) => (target.access ?? []).length > 0)
      .filter((target) => !coveredTargetKeys.has(recipientTargetKey(target)));
  }, [query.expectedAccess, visibleApplicationConnectorAccountRecipients]);

  const expectedConnectorCount = useMemo(() => new Set(
    query.expectedAccess
      .filter((target) => (target.access ?? []).length > 0)
      .map((target) => String(target.connectorId ?? ""))
      .filter(Boolean),
  ).size, [query.expectedAccess]);

  const currentConnectorRows = useMemo(() => groupConnectorTargets(availableExpectedTargets), [availableExpectedTargets]);
  const currentPreparationRows = useMemo(() => groupConnectorTargets(query.preparationTargets), [query.preparationTargets]);
  const preparationRows = accountEditorOpen && !editingAccount && creationSnapshot
    ? creationSnapshot.preparationRows : currentPreparationRows;
  const creationRows = preparationApplicationIds !== null ? preparationRows
    : creationSnapshot?.connectorRows ?? currentConnectorRows;

  const creationPlatforms = useMemo(() => {
    const byId = new Map<string, string>();
    creationRows.forEach((row) => byId.set(row.platformId, row.platformName));
    return Array.from(byId, ([id, name]) => ({ id, name })).sort((left, right) =>
      left.name.localeCompare(right.name, "es"),
    );
  }, [creationRows]);

  // Drawer cerrado por defecto (cero apertura automática de la primera cuenta)
  const [drawerAccountId, setDrawerAccountId] = useHistoryEntryViewState<string | null>(`person:${personId}:account`, null);

  const selectedDrawerAccount = useMemo(() => {
    if (!drawerAccountId) return null;
    const group = accountGroups.find((g) => g.accountId === drawerAccountId) ?? null;
    if (!group) return null;
    return {
      ...group,
      source: {
        ...group.source,
        personId: group.source.personId ?? personId ?? null,
        personName: group.source.personName ?? resolvedPersonName ?? null,
        personEmployeeNumber: group.source.personEmployeeNumber ?? resolvedPersonEmployeeNumber ?? null,
      },
    };
  }, [drawerAccountId, accountGroups, personId, resolvedPersonName, resolvedPersonEmployeeNumber]);

  // Bloqueo de controles. Los editores reciben como busy sólo la mutación real.
  const isBusy = disabled || query.isLoading || Boolean(query.error) || mutations.isBusy;

  const handleOpenNewAccount = () => {
    setCreationSnapshot({
      accounts: query.accounts, connectorRows: currentConnectorRows, preparationRows: currentPreparationRows,
      allowReuse: query.allowAccountReuseOnReplication,
    });
    setPreparationApplicationIds(currentConnectorRows.length === 0 && currentPreparationRows.length > 0 ? [] : null);
    setEditingAccount(null);
    setEditingAccountItems([]);
    setInlineAccountDraft({
      username: "", domain: "", source: "", isPrivileged: false, notes: "",
      isMainAccount: query.defaultMainAccountOnCreate
    });
    setConnectorReason("");
    setFirstAccountConnectorId("");
    setReplicateAccounts(false);
    setAccountConnectorDecisions({});
    setAccountEditorOpen(true);
  };

  const handleOpenEditAccount = (account: PersonAccountItem) => {
    const accountItems = accountGroups
      .find((group) => group.accountId === String(account.id))
      ?.items.filter((item) => isActiveStatus(item.status)) ?? [];
    setEditingAccount(account);
    setEditingMainAccount(query.mainAccount);
    setEditingAccountItems(accountItems);
    setInlineAccountDraft({
      username: account.username ?? "",
      domain: account.domain ?? "",
      source: String(account.technicalPlatformId ?? ""),
      isPrivileged: Boolean(account.isPrivileged),
      isMainAccount: Boolean(account.isMainAccount),
      notes: account.notes ?? "",
    });
    setConnectorReason("");
    setAccountEditorOpen(true);
  };

  const handleOpenAddConnector = (account: PersonAccountItem) => {
    const existingConnectorIds = new Set(
      (accountGroups.find((group) => group.accountId === String(account.id))?.items ?? [])
        .filter((item) => isActiveStatus(item.status) || item.status === 'Retiring')
        .map((item) => String(item.connectorId)),
    );
    setConnectorTargetAccount(account);
    const platformId = String(account.technicalPlatformId ?? "");
    setConnectorTargetOptions({
      expected: currentConnectorRows.filter(row => row.platformId === platformId && !existingConnectorIds.has(row.connectorId)),
      preparation: currentPreparationRows.filter(row => row.platformId === platformId),
    });
    setSelectedConnectorIdToAdd("");
    setConnectorReason("");
    setConnectorEditorOpen(true);
  };

  const buildAccountChanges = ({ draft, connectorChanges, baseChange, mainAccountChange }: AccountEditSubmission) => {
    const addedConnectors = connectorChanges
      .filter((change) => change.action === "add")
      .map(({ connectorId, connectorName, reason }) => ({ connectorId, connectorName, reason }));
    const removedChanges = new Map(
      connectorChanges
        .filter((change) => change.action === "remove")
        .map((change) => [change.connectorId, change]),
    );
    const removedRecipients = editingAccountItems.flatMap((recipient) => {
      const change = removedChanges.get(String(recipient.connectorId));
      return change
        ? [{ recipient, connectorName: change.connectorName, reason: change.reason }]
        : [];
    });

    return {
      username: draft.username,
      domain: draft.domain,
      isPrivileged: draft.isPrivileged,
      notes: draft.notes,
      baseChange,
      mainAccountChange,
      addedConnectors,
      removedRecipients,
    };
  };
  const handleConfirmEditAccount = async (submission: AccountEditSubmission) => {
    if (!editingAccount) return;
    const ok = await mutations.saveAccountChanges(editingAccount, buildAccountChanges(submission));
    if (ok) setAccountEditorOpen(false);
  };

  const buildCreationRequest = (reason: string): Parameters<typeof previewAccountCreationApprovals>[1] => {
    const decisionsList = includedCreationRows.map((row) => {
      const decision = accountConnectorDecisions[row.connectorId] ?? {
        action: "Create" as const,
        accountId: "",
      };
      return {
        connectorId: row.connectorId, action: decision.action, accountId: decision.accountId || null,
        rowVersion: decision.action === 'UseExisting'
          ? visibleAccounts.find(account => String(account.id) === decision.accountId)?.rowVersion ?? null : null,
      };
    });
    return {
      username: inlineAccountDraft.username.trim(),
      domain: inlineAccountDraft.domain.trim() || null,
      firstConnectorId: firstAccountConnectorId,
      replicate: replicateAccounts,
      preparationApplicationIds: preparationApplicationIds ?? undefined,
      decisions: decisionsList,
      isPrivileged: inlineAccountDraft.isPrivileged,
      isMainAccount: !replicateAccounts && Boolean(inlineAccountDraft.isMainAccount),
      notes: inlineAccountDraft.notes.trim() || null,
      reason: reason.trim(),
    };
  };
  const handleConfirmCreateAccount = async (reason: string) => {
    const request = buildCreationRequest(reason);
    const ok = await mutations.createAccount({ ...request, decisions: request.decisions.map(decision => ({
      ...decision, accountId: decision.accountId ?? undefined, rowVersion: decision.rowVersion ?? undefined,
    })) });
    if (ok) setAccountEditorOpen(false);
  };

  const handleConfirmAddConnector = async (reason: string, applicationIds?: string[]) => {
    if (!connectorTargetAccount || !selectedConnectorIdToAdd) return;
    const account = connectorTargetAccount;
    const ok = applicationIds
      ? await mutations.saveAccountChanges(account, {
        username: account.username, domain: account.domain, isPrivileged: account.isPrivileged, notes: account.notes,
        baseChange: { reason },
        preparation: { connectorId: selectedConnectorIdToAdd, applicationIds },
      })
      : await mutations.addConnector(String(account.id), selectedConnectorIdToAdd, reason);
    if (ok) setConnectorEditorOpen(false);
  };

  const isCreating = !editingAccount;
  const firstConnectorOptions = creationRows.filter((row) => row.platformId === inlineAccountDraft.source);
  const hasCompatibleFirstConnector = firstConnectorOptions.some(
    (row) => row.connectorId === firstAccountConnectorId,
  );
  const orderedCreationRows = firstAccountConnectorId && hasCompatibleFirstConnector
    ? creationRows
      .filter((row) => replicateAccounts || row.connectorId === firstAccountConnectorId)
      .sort((left, right) => left.connectorId === firstAccountConnectorId ? -1 : right.connectorId === firstAccountConnectorId ? 1 : 0)
    : [];
  const includedCreationRows = orderedCreationRows.filter((row, index) =>
    index === 0 || accountConnectorDecisions[row.connectorId]?.action !== "Omit");
  const omittedCreationRows = replicateAccounts
    ? orderedCreationRows.filter((row, index) => index > 0 && accountConnectorDecisions[row.connectorId]?.action === "Omit")
    : [];

  const activeSelectedAccount = editingAccount;
  const activeSelectedPlatformId = String(activeSelectedAccount?.technicalPlatformId ?? "");

  const selectedDrawerGroupPlatformId = String(selectedDrawerAccount?.source.technicalPlatformId ?? selectedDrawerAccount?.items[0]?.technicalPlatformId ?? "");
  const drawerCanAddConnector = currentConnectorRows.some(row => row.platformId === selectedDrawerGroupPlatformId)
    || currentPreparationRows.some(row => row.platformId === selectedDrawerGroupPlatformId);

  return (
    <>
      <AssignmentSectionLayout
        title="Administración de Cuentas"
        subtitle="Asignación de cuentas, conectores y accesos para la Identidad."
        className="h-full min-h-0 flex-1 overflow-hidden"
        isBusy={isBusy}
        headerRight={canCreateAccount && (
          <Button
            type="button"
            variant="ghost"
            size="xs"
            onClick={handleOpenNewAccount}
            disabled={disabled || isBusy || (query.creationOperations ?? []).some(hasActiveGovernedOperationWork)}
            className="shrink-0 px-3 gap-1.5 pr-4 pl-3"
            title="Crear cuenta"
            aria-label="Crear cuenta"
          >
            <Plus size={15} />
            <span>Crear Cuenta</span>
          </Button>
        )}
        controls={
          <SelectorSearchInput
            value={searchQuery}
            onChange={setSearchQuery}
            onClear={() => setSearchQuery("")}
            placeholder="Filtrar cuentas por nombre, plataforma o conector..."
          />
        }
      >
        {(query.creationOperations ?? []).length > 0 && (
          <div className="flex flex-wrap items-center gap-2">
            <span className="text-xs font-medium text-secondary-color">Actividad de creación</span>
            {(query.creationOperations ?? []).map(operation => (
              <GovernedOperationStatusPill key={operation.taskId} operation={operation} />
            ))}
          </div>
        )}
        {query.error && <div role="alert"><DetailPanelError
          message={query.error instanceof Error ? query.error.message : 'No se pudieron consultar las Cuentas y sus operaciones pendientes.'}
          onRetry={() => void query.refetch()}
        /></div>}
        <PersonAssignmentList
          label="Cuentas asignadas"
          items={filteredAccountGroups}
          isLoading={query.isLoading}
          loadingMessage="Cargando cuentas y conectores..."
          getItemKey={(group) => group.accountId}
          estimateSize={54}
          minHeight="auto"
          maxHeight="auto"
          emptyMessage={isSearching ? "Sin cuentas coincidentes con la búsqueda." : "No hay cuentas registradas para esta Identidad."}
          renderItem={(group) => {
            const active = isActiveStatus(group.status);
            const pendingLifecycleAction = mutations.pendingLifecycle?.accountId === group.accountId
              ? mutations.pendingLifecycle.action
              : null;
            const deletionPending = Boolean(group.source.accountDeletionPending) || group.items.some((item) => Boolean(item.accountDeletionPending));
            const retiring = group.items.some((item) => item.status === "Retiring");
            const accountOperations = accountPendingOperations(group.source);
            const governedWorkActive = (group.source.governedOperations ?? []).some(hasActiveGovernedOperationWork)
              || group.items.some(hasActiveRecipientOperation);
            const accountMutationBlocked = deletionPending || retiring || governedWorkActive;
            const activeApplicationCount = group.items.filter((item) => isActiveStatus(item.status)).length;
            const groupPlatformId = String(group.source.technicalPlatformId ?? group.items[0]?.technicalPlatformId ?? "");

            let addConnectorDisabledTooltip: string | undefined = undefined;
            if (isBusy) {
              addConnectorDisabledTooltip = "Hay una operación en curso...";
            } else if (accountMutationBlocked) {
              addConnectorDisabledTooltip = "La cuenta tiene una operación gobernada pendiente.";
            } else if (!active) {
              addConnectorDisabledTooltip = "La cuenta debe estar activa para poder agregar conectores.";
            } else if (!groupPlatformId) {
              addConnectorDisabledTooltip = "La cuenta no tiene una plataforma técnica configurada.";
            }

            const isAddConnectorDisabled = Boolean(
              isBusy || accountMutationBlocked || !active || !groupPlatformId
            );

            const viewActions: SelectionActionOption[] = [
              {
                id: `navigate-${group.accountId}`,
                label: "Ver Cuenta",
                icon: <ExternalLink className="size-4" />,
                minSelections: 0,
                onClick: () => {
                  const destination = entityListNavigation(entityNavigationTarget('account', group.accountId));
                  navigate(destination.to, { state: destination.state });
                },
              },
            ];

            const mutatingActions: SelectionActionOption[] = [
              ...(canEditAccount ? [{
                id: `edit-${group.accountId}`,
                label: "Editar Cuenta",
                icon: <Edit className="size-4" />,
                disabled: isBusy || accountMutationBlocked,
                disabledTooltip: accountMutationBlocked ? "La Cuenta tiene una operación gobernada pendiente; todavía podés consultarla." : undefined,
                minSelections: 0,
                onClick: () => handleOpenEditAccount(group.source),
              }] : []),
              ...(canChangeConnectors ? [{
                id: `add-connector-${group.accountId}`,
                label: "Agregar Conector",
                icon: <Plus className="size-4" />,
                disabled: isAddConnectorDisabled,
                disabledTooltip: addConnectorDisabledTooltip,
                minSelections: 0,
                onClick: () => handleOpenAddConnector(group.source),
              }] : []),
              ...((active ? permissions.deactivate : permissions.activate) ? [active
                ? {
                  id: `deactivate-${group.accountId}`,
                  label: "Desactivar Cuenta",
                  icon: <PowerOff className="size-4" />,
                  disabled: isBusy || accountMutationBlocked,
                  disabledTooltip: accountMutationBlocked ? "La Cuenta tiene una operación gobernada pendiente; todavía podés consultarla." : undefined,
                  minSelections: 0,
                  onClick: () => {
                    void mutations.toggleLifecycle(group.source, "deactivate");
                  },
                }
                : {
                  id: `activate-${group.accountId}`,
                  label: "Activar Cuenta",
                  icon: <Power className="size-4" />,
                  disabled: isBusy || accountMutationBlocked || activeApplicationCount === 0,
                  disabledTooltip: accountMutationBlocked
                    ? "La Cuenta tiene una operación gobernada pendiente; todavía podés consultarla."
                    : activeApplicationCount === 0
                      ? "La cuenta requiere al menos una aplicación o conector para activarse."
                      : undefined,
                  minSelections: 0,
                  onClick: () => {
                    void mutations.toggleLifecycle(group.source, "activate");
                  },
                }] : []),
              ...(permissions.delete ? [{
                id: `delete-${group.accountId}`,
                label: "Eliminar Cuenta",
                icon: <Trash2 className="size-4 text-rose-500" />,
                variant: "danger" as const,
                disabled: isBusy || accountMutationBlocked,
                disabledTooltip: accountMutationBlocked ? "La Cuenta tiene una operación gobernada pendiente; todavía podés consultarla." : undefined,
                minSelections: 0,
                onClick: () => {
                  void mutations.deleteAccount(group.source);
                },
              }] : []),
            ];

            const rowActions = disabled ? viewActions : [...viewActions, ...mutatingActions];

            const action = (
              <ActionContextMenu
                actions={rowActions}
                selectedCount={1}
                align="end"
                side="bottom"
                icon={<MoreHorizontal className="size-4 shrink-0" />}
              />
            );

            const subtitle = [
              group.platformName,
              formatAccountAssociationSummary(group.items, group.associations, group.expectedCalculationAvailable),
            ].filter(Boolean).join(" · ");
            const connectorNames = [...new Map(group.items.map(item => [String(item.connectorId),
            `${item.connectorName}${item.connectorCode ? ` (${item.connectorCode})` : ''}`])).values()];

            return (
              <PersonAssignmentRow
                key={group.accountId}
                id={group.accountId}
                title={group.accountName}
                subtitle={subtitle}
                tooltipContent={`Conectores vinculados: ${connectorNames.join(', ') || 'Ninguno'}`}
                tooltipSide="bottom"
                tooltipAlign="center"
                tooltipDisabled={accountEditorOpen || connectorEditorOpen || Boolean(drawerAccountId)}
                status={active ? "Activo" : "Inactivo"}
                statusPending={Boolean(pendingLifecycleAction)}
                statusPrefix={group.source.isMainAccount ? <Pill variant="slate" type="item" size="xs" title="Cuenta principal vigente">Principal</Pill> : undefined}
                showStatusAlongsideOperations
                deletionPending={deletionPending}
                governedOperations={accountOperations}
                action={action}
                isSelected={group.source.isMainAccount || drawerAccountId === group.accountId}
                onClick={() => setDrawerAccountId(group.accountId)}
                className="cursor-pointer hover:bg-muted/40 transition-colors"
              />
            );
          }}
        />
      </AssignmentSectionLayout>

      {/* Drawer lateral de detalle de cuenta (cerrado por defecto) */}
      <AccountDetailDrawer
        open={Boolean(selectedDrawerAccount)}
        onClose={() => setDrawerAccountId(null)}
        accountGroup={selectedDrawerAccount}
        personId={personId}
        personName={resolvedPersonName}
        personEmployeeNumber={resolvedPersonEmployeeNumber}
        disabled={disabled}
        busy={isBusy}
        canAddConnector={drawerCanAddConnector}
        onEditAccount={canEditAccount ? acc => handleOpenEditAccount(acc) : undefined}
        onAddConnector={canChangeConnectors ? acc => handleOpenAddConnector(acc) : undefined}
        onToggleAccountLifecycle={permissions.activate || permissions.deactivate ? (acc, act) => {
          if (act === 'activate' ? permissions.activate : permissions.deactivate) void mutations.toggleLifecycle(acc, act);
        } : undefined}
        onDeleteAccount={permissions.delete ? acc => {
          void mutations.deleteAccount(acc);
        } : undefined}
        onSynchronizeRecipient={canSynchronize ? item => {
          void mutations.synchronizeRecipient(item);
        } : undefined}
        onSynchronizeAll={canSynchronize ? group => {
          void mutations.synchronizeAllRecipients(group);
        } : undefined}
        onUnlinkRecipient={canChangeConnectors ? item => {
          if (selectedDrawerAccount) void mutations.unlinkRecipient(selectedDrawerAccount.source, item);
        } : undefined}
      />

      {isCreating ? (
        <PersonAccountEditorModal
          open={accountEditorOpen}
          onClose={() => setAccountEditorOpen(false)}
          disabled={disabled || query.isLoading || Boolean(query.error)}
          busy={mutations.isBusy}
          draft={inlineAccountDraft}
          onDraftChange={updateInlineAccount}
          mode={{
            type: "create",
            reason: connectorReason,
            onReasonChange: setConnectorReason,
            firstConnectorId: firstAccountConnectorId,
            onFirstConnectorChange: setFirstAccountConnectorId,
            platforms: creationPlatforms,
            firstConnectorOptions,
            replicate: replicateAccounts,
            onReplicateChange: setReplicateAccounts,
            includedRows: includedCreationRows,
            omittedRows: omittedCreationRows,
            orderedRows: orderedCreationRows,
            connectorRows: creationRows,
            expectedConnectorCount,
            visibleAccounts,
            decisions: accountConnectorDecisions,
            onDecisionChange: updateAccountConnectorDecision,
            allowAccountReuse: creationSnapshot?.allowReuse ?? query.allowAccountReuseOnReplication,
            preparation: preparationRows.length > 0 ? {
              canUseExpected: (creationSnapshot?.connectorRows ?? currentConnectorRows).length > 0,
              applicationIds: preparationApplicationIds,
              onChange: (applicationIds) => {
                if ((applicationIds === null) !== (preparationApplicationIds === null)) {
                  setFirstAccountConnectorId("");
                  setAccountConnectorDecisions({});
                  setReplicateAccounts(false);
                }
                setPreparationApplicationIds(applicationIds);
              },
            } : undefined,
            onPreviewApprovals: personId ? () => previewAccountCreationApprovals(personId, buildCreationRequest('')) : undefined,
            onConfirm: handleConfirmCreateAccount,
          }}
        />
      ) : activeSelectedAccount ? (
        <PersonAccountEditorModal
          open={accountEditorOpen}
          onClose={() => {
            setAccountEditorOpen(false);
            void query.refetch();
          }}
          disabled={disabled || query.isLoading || Boolean(query.error)}
          busy={mutations.isBusy}
          draft={inlineAccountDraft}
          onDraftChange={updateInlineAccount}
          mode={{
            type: "edit",
            account: activeSelectedAccount,
            accountItems: editingAccountItems,
            platformId: activeSelectedPlatformId,
            connectorRows: currentConnectorRows,
            mainAccount: editingMainAccount,
            mainAccountStale: editingMainAccount?.accountId !== query.mainAccount?.accountId
              || editingMainAccount?.identityRevision !== query.mainAccount?.identityRevision
              || editingMainAccount?.status !== query.mainAccount?.status
              || editingMainAccount?.pendingTaskIds.join() !== query.mainAccount?.pendingTaskIds.join(),
            deletionPending: Boolean(
              activeSelectedAccount.accountDeletionPending
              || editingAccountItems.some((item) => item.accountDeletionPending || item.status === "Retiring"),
            ),
            onConfirm: handleConfirmEditAccount,
            onPreviewApprovals: editingAccount
              ? submission => mutations.previewAccountChanges(editingAccount, buildAccountChanges(submission)) : undefined,
          }}
        />
      ) : null}

      {/* Modal de Agregar Conector a Cuenta Existente con UI moderna */}
      <PersonAccountAddConnectorModal
        open={connectorEditorOpen}
        onClose={() => setConnectorEditorOpen(false)}
        account={connectorTargetAccount}
        platformName={accountGroups.find((group) => group.accountId === String(connectorTargetAccount?.id))?.platformName}
        selectedConnectorId={selectedConnectorIdToAdd}
        onConnectorChange={(connId) => setSelectedConnectorIdToAdd(connId)}
        reason={connectorReason}
        onReasonChange={(val) => setConnectorReason(val)}
        availableConnectors={connectorTargetOptions.expected}
        preparationConnectors={connectorTargetOptions.preparation}
        disabled={disabled || query.isLoading || Boolean(query.error)}
        busy={mutations.isBusy}
        onConfirm={handleConfirmAddConnector}
        onPreviewApprovals={mutations.previewAddConnector}
      />
    </>
  );
}

export default PersonApplicationConnectorAccountRecipientsPanel;
