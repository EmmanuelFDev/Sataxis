import { useState } from 'react';
import './ConnectorOperationsLayout.css';
import { FormItem } from '@/shared/ui/FormLayout/FormLayout';
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select';
import { AssignmentSectionLayout } from '@/shared/ui/AssignmentSectionLayout';
import { ItemListOrEmpty } from '@/shared/ui/ItemListOrEmpty';
import { PopoverModal, SelectorItemRow } from '@/shared/ui/ItemListSelector';
import { ActionContextMenu } from '@/shared/ui/ActionContextMenu';
import type { SelectionActionOption } from '@/shared/ui/SelectionActions/SelectionActions.types';
import { Eye, MoreHorizontal, Pencil } from 'lucide-react';
import { mechanismOperationLabels } from '../connectorMechanisms';
import { operationDefaultsForType } from '../connectorModel';
import type { ConnectorForm, ConnectorOperationConfiguration } from '../connectorTypes';
import { OperationExecutionFields } from './OperationExecutionFields';

export function ConnectorNativeOperationsEditor({ form, disabled, onChange }: {
  form: ConnectorForm; disabled: boolean;
  onChange: (field: 'operationConfigurations', value: ConnectorOperationConfiguration[]) => void;
}) {
  const [modalOpen, setModalOpen] = useState(false);
  const [draftCustomized, setDraftCustomized] = useState(false);
  const [draftOperations, setDraftOperations] = useState<ConnectorOperationConfiguration[]>([]);

  const customized = form.operationConfigurations.length > 0;
  const savedOperations = customized ? form.operationConfigurations : operationDefaultsForType(form.type);
  const field = 'operationConfigurations';

  function openModal() {
    setDraftCustomized(customized);
    setDraftOperations(savedOperations.map(op => ({ ...op })));
    setModalOpen(true);
  }

  function closeModal() {
    setModalOpen(false);
  }

  function confirmModal() {
    if (disabled) return;
    onChange(field, draftCustomized ? draftOperations : []);
    setModalOpen(false);
  }

  const actions: SelectionActionOption[] = [
    {
      id: 'edit-native-ad',
      label: disabled ? 'Ver detalle' : 'Editar',
      icon: disabled ? <Eye className="size-4" /> : <Pencil className="size-4" />,
      minSelections: 0,
      onClick: openModal,
    },
  ];

  const items = [{ id: 'native-ad-groups' }];

  return (
    <>
      <AssignmentSectionLayout
        title="Mecanismos de acceso"
        subtitle="La membresía de grupos utiliza LDAP nativo. Sus operaciones son idempotentes y no requieren comandos."
        className="h-full min-h-0 flex-1 overflow-hidden"
      >
        <ItemListOrEmpty
          label="Mecanismos"
          items={items}
          getItemKey={item => item.id}
          estimateSize={54}
          minHeight="auto"
          maxHeight="auto"
          emptyMessage="Sin mecanismos configurados."
          renderItem={item => (
            <SelectorItemRow
              key={item.id}
              readOnly
              item={{
                id: item.id,
                name: 'Grupos de Active Directory',
                secondaryText: customized
                  ? 'LDAP nativo · Operaciones personalizadas'
                  : 'LDAP nativo · Operaciones estándar (60 s · 1 reintento)',
              }}
              onClick={openModal}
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
          )}
        />
      </AssignmentSectionLayout>

      <PopoverModal
        isOpen={modalOpen}
        onOpenChange={open => { if (!open) closeModal(); }}
        title="Grupos de Active Directory"
        subtitle="La membresía de grupos utiliza LDAP nativo. Sus operaciones son idempotentes y no requieren comandos."
        maxWidthClass="max-w-3xl"
        compact
        headerClassName="border-b border-soft pb-4"
        bodyClassName="max-h-[56dvh] pt-4 overflow-y-auto sataxis-custom-scrollbar"
        onConfirm={disabled ? undefined : confirmModal}
        confirmLabel="Aplicar cambios"
        cancelLabel={disabled ? 'Cerrar' : 'Cancelar'}
      >
        <div className="flex flex-col gap-4">
          <FormItem label="Personalizar operaciones">
            <Select disabled={disabled} value={draftCustomized ? 'yes' : 'no'} onValueChange={value => setDraftCustomized(value === 'yes')}>
              <SelectTrigger aria-label="Personalizar operaciones de Active Directory"><SelectValue /></SelectTrigger>
              <SelectContent>
                <SelectItem value="no">No personalizar</SelectItem>
                <SelectItem value="yes">Personalizar</SelectItem>
              </SelectContent>
            </Select>
          </FormItem>

          {!draftCustomized && (
            <p className="text-xs text-secondary-color">
              Consultar, asignar, revocar y verificar usan 60 segundos por intento y 1 reintento.
            </p>
          )}

          {draftCustomized && (
            <div className="divide-y divide-zinc-200/70 border-t border-zinc-200/70">
              {draftOperations.filter(operation => operation.operationType !== 'Rollback').map(operation => {
                const label = mechanismOperationLabels[operation.operationType];
                const isAutomatic = operation.executionMode === 'Automatic';
                return (
                  <div key={operation.operationType} className="flex flex-col gap-3 py-4 first:pt-3 last:pb-0">
                    <div className="flex flex-col gap-2 sm:flex-row sm:items-center sm:justify-between">
                      <span className="text-xs font-semibold text-zinc-900">{label}</span>
                      <div className="w-full sm:w-48">
                        <Select
                          disabled={disabled}
                          value={operation.executionMode}
                          onValueChange={executionMode => setDraftOperations(current =>
                            current.map(row => row.operationType === operation.operationType
                              ? { ...row, executionMode: executionMode as 'Automatic' | 'Unavailable' }
                              : row))}
                        >
                          <SelectTrigger aria-label={`${label}: modo nativo`}><SelectValue /></SelectTrigger>
                          <SelectContent>
                            <SelectItem value="Automatic">Automática</SelectItem>
                            <SelectItem value="Unavailable">No disponible</SelectItem>
                          </SelectContent>
                        </Select>
                      </div>
                    </div>
                    {isAutomatic && (
                      <div className="pt-1">
                        <OperationExecutionFields
                          value={operation}
                          disabled={disabled}
                          unavailable={false}
                          nativeIdempotency
                          onChange={change => setDraftOperations(current =>
                            current.map(row => row.operationType === operation.operationType
                              ? { ...row, ...change }
                              : row))}
                        />
                      </div>
                    )}
                  </div>
                );
              })}
            </div>
          )}
        </div>
      </PopoverModal>
    </>
  );
}
