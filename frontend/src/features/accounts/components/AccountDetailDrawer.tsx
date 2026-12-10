import { useMemo, useState } from 'react';
import { Button } from '@/components/ui/button';
import { Drawer, DrawerClose, DrawerContent } from '@/components/ui/drawer';
import { SplitDetailHeader } from '@/shared/ui/SplitLayout/SplitDetailHeader';
import { ActionContextMenu } from '@/shared/ui/ActionContextMenu';
import type { SelectionActionOption } from '@/shared/ui/SelectionActions/SelectionActions.types';
import type { EntityId } from '@/shared/entityId';
import type {
  AccountGroupData,
  PersonAccountItem,
  PersonAccountRecipientItem,
} from '@/features/persons/accounts/domain/personAccountRecipientTypes';
import { hasActiveGovernedOperationWork } from '@/shared/governed-operations/governedOperationSchema';
import {
  Edit,
  Loader2,
  MoreHorizontal,
  Plus,
  Power,
  PowerOff,
  RefreshCw,
  Trash2,
} from 'lucide-react';
import { useAccountViewDetail } from '../hooks/useAccountViewDetail';
import { AccountDetailView } from './AccountDetailView';

export interface AccountDetailDrawerProps {
  open?: boolean;
  onClose: () => void;
  accountId?: string | null;
  accountGroup?: AccountGroupData | null;
  personId?: EntityId | null;
  personName?: string | null;
  personEmployeeNumber?: string | null;
  readOnly?: boolean;
  disabled?: boolean;
  busy?: boolean;
  canAddConnector?: boolean;
  defaultTab?: 'resumen' | 'accesos';
  loadState?: { message: string; error?: boolean; onRetry?: () => void };

  // Callbacks de acciones sobre la cuenta (tres puntos horizontal en header)
  onEditAccount?: (account: PersonAccountItem) => void;
  onAddConnector?: (account: PersonAccountItem) => void;
  onToggleAccountLifecycle?: (account: PersonAccountItem, action: 'activate' | 'deactivate') => void;
  onDeleteAccount?: (account: PersonAccountItem) => void;
  onSynchronizeAll?: (accountGroup: AccountGroupData) => void;

  // Callbacks de acciones a nivel de receptores/aplicaciones
  onSynchronizeRecipient?: (item: PersonAccountRecipientItem) => void;
  onUnlinkRecipient?: (item: PersonAccountRecipientItem) => void;
}

export function AccountDetailDrawer(props: AccountDetailDrawerProps) {
  const isOpen = props.open ?? Boolean(props.accountId || props.accountGroup);
  return isOpen ? <OpenAccountDetailDrawer {...props} /> : null;
}

function OpenAccountDetailDrawer({
  open,
  onClose,
  accountId = null,
  accountGroup = null,
  readOnly = false,
  disabled = false,
  busy = false,
  canAddConnector = false,
  defaultTab = 'resumen',
  loadState,
  onEditAccount,
  onAddConnector,
  onToggleAccountLifecycle,
  onDeleteAccount,
  onSynchronizeAll,
  onSynchronizeRecipient,
  onUnlinkRecipient,
}: AccountDetailDrawerProps) {
  const [isMaximized, setIsMaximized] = useState(false);

  // Todos los puntos de entrada consultan el mismo contrato completo.
  const detailId = accountId ?? accountGroup?.accountId ?? null;
  const query = useAccountViewDetail(detailId);

  const view = query.data;
  const queriedAccount = view?.detail.account;
  const ready = !query.isError && queriedAccount?.id === detailId && !queriedAccount.isDeleted;
  const isLoading = Boolean(detailId && (query.isLoading || (query.isFetching && !ready)));
  const isError = Boolean(detailId && (query.isError || (view && !ready)));

  const isOpen = open !== undefined ? open : Boolean(accountId || accountGroup);

  const actionGroup = useMemo<AccountGroupData | null>(() => {
    if (!ready || !view || !accountGroup || accountGroup.accountId !== detailId) return null;
    const account = view.detail.account;
    return { ...accountGroup, accountName: account.username, status: account.status,
      platformName: account.technicalPlatformName ?? '', accountDeletionPending: account.deletionPending,
      items: view.items, hasPerson: view.hasPerson,
      source: { ...accountGroup.source, ...account, technicalPlatform: account.technicalPlatformName,
        accountDeletionPending: account.deletionPending, accountDeletionTaskId: account.deletionTaskId } };
  }, [ready, view, accountGroup, detailId]);
  const source = actionGroup?.source;
  const active = source?.status === 'Active';
  const deletionPending = Boolean(
    actionGroup?.accountDeletionPending
    || source?.accountDeletionPending
    || actionGroup?.items.some((item) => item.accountDeletionPending)
  );
  const retiring = Boolean(actionGroup?.items.some((item) => item.status === 'Retiring'));
  const governedWorkActive = Boolean(
    (source?.governedOperations ?? []).some(hasActiveGovernedOperationWork)
    || view?.detail.technicalConnections.some(connection => connection.governedOperations.some(hasActiveGovernedOperationWork))
    || actionGroup?.items.some(
      (item) =>
        (item.governedOperations ?? []).some(hasActiveGovernedOperationWork)
        || (item.connectorIdentities ?? []).some((identity) =>
          (identity.governedOperations ?? []).some(hasActiveGovernedOperationWork)
        )
    )
  );
  const accountMutationBlocked = deletionPending || retiring || governedWorkActive;
  const activeApplicationCount = actionGroup?.items.filter((item) => item.status === 'Active').length ?? 0;

  // Acciones de cuenta consolidadas en el menú de tres puntos horizontal en el header
  const drawerActions = useMemo<SelectionActionOption[]>(() => {
    if (!actionGroup || !source || readOnly) return [];

    const actions: SelectionActionOption[] = [];

    if (onSynchronizeAll) {
      actions.push({
        id: `sync-all-${actionGroup.accountId}`,
        label: 'Sincronizar todas las Aplicaciones',
        icon: <RefreshCw className="size-4" />,
        disabled: disabled || busy || deletionPending || retiring || !active || activeApplicationCount === 0,
        disabledTooltip: deletionPending || retiring
          ? 'La Cuenta tiene una eliminación o un retiro pendiente.'
          : !active
            ? 'La cuenta debe estar activa para sincronizar.'
            : activeApplicationCount === 0
              ? 'No hay aplicaciones activas para sincronizar.'
              : undefined,
        minSelections: 0,
        onClick: () => onSynchronizeAll(actionGroup),
      });
    }

    if (onEditAccount) {
      actions.push({
        id: `edit-${actionGroup.accountId}`,
        label: 'Editar Cuenta',
        icon: <Edit className="size-4" />,
        disabled: disabled || busy || accountMutationBlocked,
        disabledTooltip: accountMutationBlocked
          ? 'No se puede editar una cuenta con operaciones pendientes.'
          : undefined,
        minSelections: 0,
        onClick: () => onEditAccount(source),
      });
    }

    if (onAddConnector) {
      actions.push({
        id: `add-connector-${actionGroup.accountId}`,
        label: 'Agregar Conector',
        icon: <Plus className="size-4" />,
        disabled: disabled || busy || accountMutationBlocked || !canAddConnector,
        disabledTooltip: accountMutationBlocked
          ? 'No se pueden agregar conectores con operaciones pendientes.'
          : !canAddConnector
            ? 'No hay conectores pendientes disponibles para esta cuenta.'
            : undefined,
        minSelections: 0,
        onClick: () => onAddConnector(source),
      });
    }

    if (onToggleAccountLifecycle) {
      actions.push({
        id: `toggle-lifecycle-${actionGroup.accountId}`,
        label: active ? 'Desactivar Cuenta' : 'Activar Cuenta',
        icon: active ? <PowerOff className="size-4" /> : <Power className="size-4" />,
        disabled: disabled || busy || accountMutationBlocked,
        disabledTooltip: accountMutationBlocked
          ? 'No se puede cambiar el estado de una cuenta con operaciones pendientes.'
          : undefined,
        minSelections: 0,
        onClick: () => onToggleAccountLifecycle(source, active ? 'deactivate' : 'activate'),
      });
    }

    if (onDeleteAccount) {
      actions.push({
        id: `delete-${actionGroup.accountId}`,
        label: 'Eliminar Cuenta',
        icon: <Trash2 className="size-4 text-rose-500" />,
        variant: 'danger',
        disabled: disabled || busy || accountMutationBlocked,
        disabledTooltip: accountMutationBlocked
          ? 'La cuenta ya tiene una baja en proceso.'
          : undefined,
        minSelections: 0,
        onClick: () => onDeleteAccount(source),
      });
    }

    return actions;
  }, [
    actionGroup,
    source,
    readOnly,
    onSynchronizeAll,
    disabled,
    busy,
    accountMutationBlocked,
    active,
    activeApplicationCount,
    onEditAccount,
    onAddConnector,
    canAddConnector,
    onToggleAccountLifecycle,
    onDeleteAccount,
  ]);

  const detailActionsNode = !readOnly && drawerActions.length > 0 ? (
    <ActionContextMenu
      actions={drawerActions}
      selectedCount={1}
      align="end"
      side="bottom"
      icon={<MoreHorizontal className="size-4 shrink-0" />}
      title="Acciones de la Cuenta"
    />
  ) : undefined;

  const title = ready ? queriedAccount.username : 'Detalle de Cuenta';

  if (!isOpen && !accountId && !accountGroup) return null;

  return (
    <Drawer
      open={isOpen}
      onOpenChange={(openState) => {
        if (!openState) onClose();
      }}
      swipeDirection="right"
    >
      <DrawerContent
        style={{ width: isMaximized ? '92vw' : '56rem', maxWidth: '96vw' }}
        className="border border-soft rounded-2xl m-2 bg-[#fffefe] dark:bg-background shadow-2xl p-0 flex flex-col overflow-hidden outline-none"
      >
        <SplitDetailHeader
          title={title}
          detailActions={detailActionsNode}
          layoutMode="drawer"
          isDrawer
          isMaximized={isMaximized}
          onToggleExpand={() => setIsMaximized((prev) => !prev)}
          onClose={onClose}
          renderCloseButton={(closeBtn) => <DrawerClose render={closeBtn} />}
          borderBottom
        />
        <div className="flex-1 min-h-0 overflow-y-auto sataxis-custom-scrollbar flex flex-col">
          {loadState && !accountGroup && !view && (
            <div className="p-5 flex flex-col gap-4">
              <p role={loadState.error ? 'alert' : 'status'} className="text-secondary-color">
                {loadState.message}
              </p>
              {loadState.onRetry && (
                <Button type="button" variant="outline" size="sm" onClick={loadState.onRetry}>
                  Reintentar
                </Button>
              )}
            </div>
          )}

          {isLoading && (
            <div className="flex flex-1 flex-col items-center justify-center gap-2 py-20 text-secondary-color">
              <Loader2 className="size-6 animate-spin text-primary-color" />
              <span className="text-xs">Cargando detalle de la Cuenta...</span>
            </div>
          )}

          {isError && !isLoading && (
            <div className="m-5 flex flex-col gap-2 rounded-xl border border-rose-200 bg-rose-50/60 p-4 text-xs text-rose-900 dark:bg-rose-950/30 dark:text-rose-200">
              <strong className="font-semibold">No se pudo cargar el detalle</strong>
              <span>
                {query.error instanceof Error
                  ? query.error.message
                  : 'No se pudo consultar la Cuenta o no se encuentra disponible.'}
              </span>
              <button
                type="button"
                className="mt-1 inline-flex self-start items-center gap-1.5 rounded border border-rose-300 px-3 py-1 font-medium hover:bg-rose-100 dark:hover:bg-rose-900 transition-colors cursor-pointer"
                onClick={() => void query.refetch()}
              >
                <RefreshCw className="size-3.5" /> Reintentar
              </button>
            </div>
          )}

          {ready && view && !isLoading && (
            <AccountDetailView
              view={view}
              readOnly={readOnly}
              disabled={disabled}
              busy={busy}
              defaultTab={defaultTab}
              onClose={onClose}
              onSynchronizeRecipient={onSynchronizeRecipient}
              onUnlinkRecipient={onUnlinkRecipient}
            />
          )}
        </div>
      </DrawerContent>
    </Drawer>
  );
}

export default AccountDetailDrawer;
