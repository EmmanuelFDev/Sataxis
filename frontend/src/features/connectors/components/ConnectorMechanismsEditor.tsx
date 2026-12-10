import { useMemo, useState } from 'react';
import './ConnectorOperationsLayout.css';
import { Button } from '@/components/ui/button';
import { Input } from '@/components/ui/input';
import { Textarea } from '@/components/ui/textarea';
import { ConnectorMechanismOperationsEditor } from './ConnectorMechanismOperationsEditor';
import { ConnectorSqlExample } from './ConnectorSqlExample';
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select';
import { FormGrid, FormItem } from '@/shared/ui/FormLayout/FormLayout';
import { InlineCallout } from '@/shared/ui/InlineCallout';
import { AssignmentSectionLayout } from '@/shared/ui/AssignmentSectionLayout';
import { normalizeSearchText } from '@/shared/utils/textSearch';
import { ItemListOrEmpty } from '@/shared/ui/ItemListOrEmpty';
import { PopoverModal, SelectorItemRow } from '@/shared/ui/ItemListSelector';
import { SelectorSearchInput } from '@/shared/ui/ItemListSelector/SelectorSearchInput';
import { ActionContextMenu } from '@/shared/ui/ActionContextMenu';
import type { SelectionActionOption } from '@/shared/ui/SelectionActions/SelectionActions.types';
import { Pill } from '@/shared/ui/Pill/Pill';
import { StatusIndicatorPill } from '@/components/PriorityPill';
import { Eye, MoreHorizontal, Pencil, Plus, Trash2 } from 'lucide-react';

import type { ConnectorForm, ConnectorKind } from '../connectorTypes';
import { canGenerateSqlInventory, mechanismKinds, mechanismLabels, mechanismNameError, newMechanism, type ConnectorMechanism } from '../connectorMechanisms';
import { inventoryQueryExample, type SqlAccountTable } from '../connectorSqlExamples';

function revokeDescription(item: ConnectorMechanism) {
  const operation = item.operations.find(entry => entry.operationType === 'Revoke');
  if (operation?.executionMode === 'Unavailable') return 'La operación no está disponible.';
  if (item.minimumAccessReference?.trim()) return `Se conserva la Cuenta con el perfil mínimo ${item.minimumAccessReference.trim()}. Si ya tiene ese perfil, no se modifica.`;
  if (operation?.commandTemplate != null) return operation.commandTemplate.trim()
    ? 'Se ejecuta la sentencia personalizada de Revocar. Esa sentencia determina si la fila se conserva o se elimina.'
    : 'Falta completar la sentencia personalizada de Revocar.';
  return item.statusColumn
    ? 'La operación estándar cambia el estado al valor revocado y conserva la fila.'
    : 'La operación estándar elimina la fila del acceso.';
}

function summarizeMechanism(item: ConnectorMechanism): string {
  const parts: string[] = [mechanismLabels[item.kind]];
  if (item.kind === 'SqlEntitlementTable' && item.table) {
    parts.push(item.schema ? `${item.schema}.${item.table}` : item.table);
  }
  const customizedOps = item.operations.length > 0;
  parts.push(customizedOps ? 'Operaciones personalizadas' : 'Operaciones estándar');
  return parts.join(' · ');
}

export function ConnectorMechanismsEditor({ type, accountSource = 'Native', accountTable, value, disabled, error, onChange }: {
  type: ConnectorKind | ''; accountSource?: ConnectorForm['accountSource']; value: ConnectorMechanism[]; disabled: boolean; onChange: (value: ConnectorMechanism[]) => void;
  accountTable?: SqlAccountTable;
  error?: string;
  onOpenApplicationCode?: () => void;
}) {
  const kinds = mechanismKinds(type, accountSource);
  const sqlCommands = type === 'SqlServer' || type === 'GenericOdbc';
  const availableKinds = sqlCommands ? kinds.filter(kind => !value.some(item => item.kind === kind)) : kinds;
  const unavailable = !['SqlServer', 'GenericOdbc', 'PowerShell', 'CommandLine', 'ActiveDirectoryLdap'].includes(type);

  const [search, setSearch] = useState('');
  const [modalMode, setModalMode] = useState<'create' | 'edit' | 'view' | null>(null);
  const [draft, setDraft] = useState<ConnectorMechanism | null>(null);

  const filteredItems = useMemo(() => {
    const term = normalizeSearchText(search);
    if (!term) return value;
    return value.filter(item =>
      normalizeSearchText(item.name).includes(term)
      || normalizeSearchText(mechanismLabels[item.kind]).includes(term)
      || normalizeSearchText(item.table).includes(term),
    );
  }, [value, search]);

  if (type === 'ActiveDirectoryLdap') {
    return (
      <p className="text-xs text-[var(--text-placeholder-color)] mt-0.5">
        La membresía de grupos utiliza LDAP nativo. No requiere agregar mecanismos ni comandos.
      </p>
    );
  }

  function openCreate() {
    if (disabled || availableKinds.length === 0) return;
    setDraft(newMechanism(availableKinds[0], value));
    setModalMode('create');
  }

  function openEdit(item: ConnectorMechanism) {
    setDraft({
      ...item,
      operations: item.operations.map(op => ({ ...op })),
    });
    setModalMode(disabled ? 'view' : 'edit');
  }

  function closeModal() {
    setModalMode(null);
    setDraft(null);
  }

  function updateDraft(change: Partial<ConnectorMechanism>) {
    setDraft(current => (current ? { ...current, ...change } : current));
  }

  function changeDraftKind(nextKind: ConnectorMechanism['kind']) {
    const created = newMechanism(nextKind, value);
    setDraft(current => (current ? { ...created, id: current.id } : created));
  }

  const draftComparisonList = useMemo(() => {
    if (!draft) return value;
    return modalMode === 'create'
      ? [...value, draft]
      : value.map(item => (item.id === draft.id ? draft : item));
  }, [draft, modalMode, value]);

  const draftNameError = draft && modalMode !== 'view'
    ? mechanismNameError(draft, draftComparisonList)
    : undefined;

  function confirmModal() {
    if (!draft || modalMode === 'view' || draftNameError) return;
    if (modalMode === 'create') {
      onChange([...value, draft]);
    } else {
      onChange(value.map(item => (item.id === draft.id ? draft : item)));
    }
    closeModal();
  }

  const draftCompatible = draft ? (!sqlCommands || kinds.includes(draft.kind)) : true;
  const draftCanCustomize = !unavailable && draftCompatible;
  const draftCanGenerateInventory = draft ? (type === 'SqlServer' && canGenerateSqlInventory(accountSource, draft.kind)) : false;
  const isModalReadOnly = disabled || modalMode === 'view';

  const subtitle = type === 'SqlServer' && accountSource === 'Native'
    ? 'Opcional para usuarios nativos: agregá un mecanismo para personalizar operaciones o usar una tabla de accesos.'
    : 'Configurá una vez cada tipo de mecanismo. Los Roles y Permisos eligen esta configuración.';

  return (
    <>
      <AssignmentSectionLayout
        title="Mecanismos de acceso"
        subtitle={subtitle}
        className="h-full min-h-0 flex-1 overflow-hidden"
        headerRight={availableKinds.length > 0 ? (
          <Button
            type="button"
            variant="ghost"
            size="xs"
            className="shrink-0 gap-1.5 px-3"
            disabled={disabled}
            onClick={openCreate}
          >
            <Plus size={15} />
            <span>Agregar mecanismo</span>
          </Button>
        ) : undefined}
        controls={(
          <SelectorSearchInput
            value={search}
            onChange={setSearch}
            onClear={() => setSearch('')}
            placeholder="Buscar mecanismo por nombre, tipo o tabla..."
          />
        )}
      >
        {unavailable && (
          <InlineCallout tone="warning" size="sm" className="mb-2">
            Se puede definir el acceso. El adaptador no dispone de ejecución productiva habilitada; sus operaciones permanecen no disponibles.
          </InlineCallout>
        )}
        {error && (
          <InlineCallout tone="danger" size="sm" className="mb-2 font-medium">
            {error}
          </InlineCallout>
        )}

        <ItemListOrEmpty
          label="Mecanismos"
          items={filteredItems}
          getItemKey={item => item.id}
          estimateSize={54}
          minHeight="auto"
          maxHeight="auto"
          emptyMessage={search.trim()
            ? 'No hay mecanismos que coincidan con la búsqueda.'
            : 'Todavía no hay mecanismos configurados.'}
          renderItem={item => {
            const compatible = !sqlCommands || kinds.includes(item.kind);
            const actions: SelectionActionOption[] = [
              {
                id: `edit-${item.id}`,
                label: disabled ? 'Ver detalle' : 'Editar',
                icon: disabled ? <Eye className="size-4" /> : <Pencil className="size-4" />,
                minSelections: 0,
                onClick: () => openEdit(item),
              },
              ...(!disabled ? [{
                id: `remove-${item.id}`,
                label: 'Eliminar',
                icon: <Trash2 className="size-4 text-rose-500" />,
                variant: 'danger' as const,
                minSelections: 0,
                onClick: () => onChange(value.filter(entry => entry.id !== item.id)),
              }] : []),
            ];

            const statusIndicator = (
              <div className="flex shrink-0 items-center gap-1.5">
                {!compatible && <Pill variant="amber" size="xs">Incompatible</Pill>}
                {!item.enabled && <StatusIndicatorPill value="Inactivo" minimal={false} />}
              </div>
            );

            return (
              <SelectorItemRow
                key={item.id}
                readOnly
                item={{
                  id: item.id,
                  name: item.name || 'Mecanismo sin nombre',
                  secondaryText: summarizeMechanism(item),
                  statusIndicator,
                }}
                onClick={() => openEdit(item)}
                className="cursor-pointer"
                action={(
                  <ActionContextMenu
                    actions={actions}
                    selectedCount={1}
                    align="end"
                    side="bottom"
                    title="Acciones del mecanismo"
                    icon={<MoreHorizontal className="size-4 shrink-0" />}
                  />
                )}
              />
            );
          }}
        />
      </AssignmentSectionLayout>

      <PopoverModal
        isOpen={Boolean(modalMode && draft)}
        onOpenChange={open => { if (!open) closeModal(); }}
        title={modalMode === 'create'
          ? 'Nuevo mecanismo de acceso'
          : draft?.name || 'Mecanismo de acceso'}
        subtitle={draft ? mechanismLabels[draft.kind] : undefined}
        maxWidthClass="max-w-3xl"
        compact
        headerClassName="border-b border-soft pb-4"
        bodyClassName="max-h-[56dvh] pt-4 overflow-y-auto sataxis-custom-scrollbar"
        onConfirm={isModalReadOnly ? undefined : confirmModal}
        confirmDisabled={Boolean(draftNameError)}
        confirmLabel={modalMode === 'create' ? 'Agregar mecanismo' : 'Aplicar cambios'}
        cancelLabel={isModalReadOnly ? 'Cerrar' : 'Cancelar'}
      >
        {draft && (
          <div className="flex flex-col gap-5">
            {!draftCompatible && (
              <InlineCallout tone="warning" size="sm">
                Esta configuración requiere usuarios de la base de datos. Cambiá el origen de cuentas o eliminá esta configuración antes de guardar.
              </InlineCallout>
            )}

            {modalMode === 'create' && availableKinds.length > 1 && (
              <FormItem label="Tipo de mecanismo">
                <Select value={draft.kind} onValueChange={kind => changeDraftKind(kind as ConnectorMechanism['kind'])}>
                  <SelectTrigger aria-label="Nuevo mecanismo"><SelectValue /></SelectTrigger>
                  <SelectContent>
                    {availableKinds.map(kind => (
                      <SelectItem key={kind} value={kind}>{mechanismLabels[kind]}</SelectItem>
                    ))}
                  </SelectContent>
                </Select>
              </FormItem>
            )}

            <FormGrid cols={2}>
              <FormItem label="Nombre" error={draftNameError}>
                <Input
                  aria-label="Nombre de la configuración"
                  aria-invalid={Boolean(draftNameError)}
                  required
                  disabled={isModalReadOnly}
                  value={draft.name}
                  maxLength={128}
                  onChange={event => updateDraft({ name: event.target.value })}
                />
              </FormItem>
              <FormItem label="Estado">
                <Select
                  disabled={isModalReadOnly}
                  value={draft.enabled ? 'enabled' : 'disabled'}
                  onValueChange={state => updateDraft({ enabled: state === 'enabled' })}
                >
                  <SelectTrigger aria-label="Estado del mecanismo"><SelectValue /></SelectTrigger>
                  <SelectContent>
                    <SelectItem value="enabled">Habilitado</SelectItem>
                    <SelectItem value="disabled">Deshabilitado</SelectItem>
                  </SelectContent>
                </Select>
              </FormItem>
            </FormGrid>

            {draft.kind === 'SqlEntitlementTable' && (
              <div className="flex flex-col gap-3 border-t border-zinc-200/70 pt-4">
                <div className="flex flex-col gap-0.5">
                  <h4 className="text-xs font-semibold text-zinc-900">Mapeo de tabla de accesos</h4>
                  <p className="text-xs text-secondary-color">Indicá la tabla y las columnas físicas donde se registran los accesos.</p>
                </div>
                <FormGrid cols={2}>
                  {([['schema', 'Esquema'], ['table', 'Tabla de accesos'], ['accountColumn', 'Columna de cuenta'], ['accessColumn', 'Columna del permiso o rol'], ['applicationColumn', 'Columna de aplicación (opcional)'], ['statusColumn', 'Columna de estado (opcional)']] as const).map(([key, label]) => (
                    <FormItem
                      key={key}
                      label={label}
                      hint={key === 'applicationColumn' ? 'Nombre de la columna física, por ejemplo SisID. El valor se configura en Aplicación → Conectores → Configurar...' : undefined}
                    >
                      <Input
                        aria-label={label}
                        disabled={isModalReadOnly}
                        maxLength={128}
                        value={draft[key]}
                        onChange={event => updateDraft(
                          key === 'statusColumn' && !event.target.value.trim()
                            ? { statusColumn: '', activeValue: '', revokedValue: '' }
                            : { [key]: event.target.value },
                        )}
                      />
                    </FormItem>
                  ))}
                  {draft.applicationColumn && (
                    <FormItem label="Tipo del identificador de aplicación">
                      <Select
                        disabled={isModalReadOnly}
                        value={draft.applicationIdentifierType ?? 'Text'}
                        onValueChange={nextType => {
                          if (nextType === 'Text' || nextType === 'Int32' || nextType === 'Int64') {
                            updateDraft({ applicationIdentifierType: nextType });
                          }
                        }}
                      >
                        <SelectTrigger aria-label="Tipo del identificador de aplicación"><SelectValue /></SelectTrigger>
                        <SelectContent>
                          <SelectItem value="Text">Texto</SelectItem>
                          <SelectItem value="Int32">Entero (int)</SelectItem>
                          <SelectItem value="Int64">Entero largo (bigint)</SelectItem>
                        </SelectContent>
                      </Select>
                    </FormItem>
                  )}
                  <FormItem label="La columna de cuenta contiene">
                    <Select
                      disabled={isModalReadOnly}
                      value={draft.accountKey}
                      onValueChange={accountKey => updateDraft({ accountKey: accountKey as ConnectorMechanism['accountKey'] })}
                    >
                      <SelectTrigger aria-label="Valor de la columna de cuenta"><SelectValue /></SelectTrigger>
                      <SelectContent>
                        <SelectItem value="Name">Nombre de usuario</SelectItem>
                        <SelectItem value="ExternalId">Identificador de cuenta</SelectItem>
                      </SelectContent>
                    </Select>
                  </FormItem>
                  {draft.statusColumn && (
                    <>
                      {([['activeValue', 'Valor activo'], ['revokedValue', 'Valor revocado']] as const).map(([key, label]) => (
                        <FormItem key={key} label={label}>
                          <Input aria-label={label} disabled={isModalReadOnly} maxLength={128} value={draft[key]} onChange={event => updateDraft({ [key]: event.target.value })} />
                        </FormItem>
                      ))}
                    </>
                  )}
                  <FormItem label="Perfil mínimo obligatorio (opcional)" hint="Para una tabla con un único perfil por Cuenta. Al revocar otro perfil se conserva éste; revocar el propio mínimo no modifica la Cuenta." className="col-span-full">
                    <Input aria-label="Perfil mínimo obligatorio (opcional)" disabled={isModalReadOnly} maxLength={512} value={draft.minimumAccessReference ?? ''} onChange={event => updateDraft({ minimumAccessReference: event.target.value })} />
                  </FormItem>
                </FormGrid>
                <div className="flex flex-col gap-0.5 rounded-lg border border-zinc-200/80 bg-[#f7f7f8] px-3 py-2.5">
                  <span className="text-xs font-medium text-zinc-900">Cómo se revoca el acceso</span>
                  <p className="text-xs text-secondary-color">{revokeDescription(draft)}</p>
                </div>
              </div>
            )}

            {sqlCommands && (
              <div className="flex flex-col gap-3 border-t border-zinc-200/70 pt-4">
                <div className="flex flex-col gap-0.5">
                  <h4 className="text-xs font-semibold text-zinc-900">Inventario de accesos</h4>
                  <p className="text-xs text-secondary-color">
                    Cada consulta devuelve únicamente los accesos vigentes de este mecanismo. Una Cuenta sin accesos no produce filas.
                  </p>
                </div>
                {draftCanGenerateInventory && (
                  <FormItem label="Inventario">
                    <Select
                      disabled={isModalReadOnly}
                      value={draft.inventoryMode}
                      onValueChange={inventoryMode => updateDraft({ inventoryMode: inventoryMode as ConnectorMechanism['inventoryMode'] })}
                    >
                      <SelectTrigger aria-label={`Inventario de ${draft.name}`}><SelectValue /></SelectTrigger>
                      <SelectContent>
                        <SelectItem value="Standard">No personalizar</SelectItem>
                        <SelectItem value="Custom">Personalizar</SelectItem>
                      </SelectContent>
                    </Select>
                  </FormItem>
                )}
                {!draftCanGenerateInventory && (
                  <p className="text-xs text-secondary-color">Este mecanismo requiere consultas personalizadas para demostrar cobertura de sus accesos.</p>
                )}
                {(!draftCanGenerateInventory || draft.inventoryMode === 'Custom') && [false, true].map(scoped => {
                  const label = scoped ? 'Consulta personalizada de accesos acotada por cuentas' : 'Consulta personalizada de inventario de accesos';
                  const id = `connector-${draft.id}-${scoped ? 'scoped' : 'full'}-inventory`;
                  return (
                    <FormItem key={id} label={label} htmlFor={id} required className="relative" labelClassName="pr-8 min-h-6">
                      <ConnectorSqlExample
                        label={label}
                        query={inventoryQueryExample(accountSource, draft, scoped, accountTable)}
                        description={`Devuelve UserName, ExternalAccountId y AccessCode de los accesos vigentes de este mecanismo.${draft.kind === 'SqlCustomCommand' ? ' Devolvé también ExternalScope cuando existan accesos con ámbito, incluso si no hay filas. Vacío identifica sólo accesos sin ámbito.' : ''} Adaptá el ejemplo al origen; los identificadores deben coincidir con los de identificación de cuentas.${scoped ? ' Conservá {{SATAxisExternalAccountIdParameters}} sin comillas: SATAxis lo reemplaza por parámetros para las cuentas seleccionadas.' : ' Incluí todas las cuentas con accesos; una cuenta sin accesos no genera filas.'}`}
                      />
                      <Textarea
                        id={id}
                        disabled={isModalReadOnly}
                        required
                        maxLength={32000}
                        rows={5}
                        className="font-mono text-[13px]"
                        value={scoped ? draft.scopedAccessQuery : draft.accessQuery}
                        onChange={event => updateDraft(scoped ? { scopedAccessQuery: event.target.value } : { accessQuery: event.target.value })}
                      />
                    </FormItem>
                  );
                })}
              </div>
            )}

            {draftCanCustomize && (
              <div className="border-t border-zinc-200/70 pt-4">
                <ConnectorMechanismOperationsEditor
                  type={type}
                  value={draft}
                  disabled={isModalReadOnly}
                  onChange={operations => updateDraft({ operations })}
                />
              </div>
            )}
          </div>
        )}
      </PopoverModal>
    </>
  );
}
