import { useEffect, useState } from 'react';
import { Input } from '@/components/ui/input';
import { FormItem, FormSection } from '@/shared/ui/FormLayout/FormLayout';
import { PopoverModal } from '@/shared/ui/ItemListSelector/PopoverModal';
import { useUnsavedChangesGuard } from '@/shared/hooks/useUnsavedChangesGuard';
import { normalizeApplicationIdentifier, type ApplicationIdentifierConfiguration } from '../domain/applicationConnectorConfiguration';

export interface ApplicationConnectorConfigurationDialogProps {
  connectorName: string;
  configuration: ApplicationIdentifierConfiguration;
  initialValue: string;
  readOnly: boolean;
  hasTechnicalAccesses: boolean;
  onApply: (value: string) => void;
  onClose: () => void;
  onDirtyChange: (dirty: boolean) => void;
  registerBeforeClose: (guard: (() => Promise<boolean>) | null, markDiscarded?: () => void) => void;
}

export function ApplicationConnectorConfigurationDialog({ connectorName, configuration, initialValue,
  readOnly, hasTechnicalAccesses, onApply, onClose, onDirtyChange, registerBeforeClose,
}: ApplicationConnectorConfigurationDialogProps) {
  // Snapshot propio: una recarga no reemplaza el valor ni la versión del borrador abierto.
  const [initial] = useState(initialValue);
  const [value, setValue] = useState(initial);
  const [error, setError] = useState('');
  const dirty = value !== initial;
  const guard = useUnsavedChangesGuard(dirty, false, { registerBeforeClose: false, blockStateChanges: true });
  useEffect(() => { onDirtyChange(dirty); return () => onDirtyChange(false); }, [dirty, onDirtyChange]);
  useEffect(() => {
    registerBeforeClose(guard.confirmDiscard, guard.markSaved);
    return () => registerBeforeClose(null);
  }, [guard.confirmDiscard, guard.markSaved, registerBeforeClose]);
  const disabled = readOnly || hasTechnicalAccesses;
  function apply() {
    if (disabled) return;
    try {
      const normalized = normalizeApplicationIdentifier(value, configuration.type);
      onApply(normalized);
      guard.markSaved();
      onClose();
    } catch (cause) { setError(cause instanceof Error ? cause.message : 'Revise el identificador externo.'); }
  }
  return <PopoverModal isOpen title={disabled ? `Identificador de ${connectorName}` : `Configurar ${connectorName}`} compact trapFocus maxWidthClass="max-w-lg"
    onOpenChange={open => { if (!open) void guard.discardThen(onClose); }}
    onConfirm={disabled ? undefined : apply} closeOnConfirm={false} confirmLabel="Aplicar" cancelLabel={disabled ? 'Cerrar' : 'Cancelar'}>
    <FormSection cols={1}>
      <FormItem label="Identificador externo de la Aplicación" htmlFor="application-external-identifier" error={error}
        hint={`Valor de ${configuration.column}. Tipo: ${configuration.type === 'Text' ? 'texto' : configuration.type === 'Int32' ? 'entero (int)' : 'entero largo (bigint)'}.`}>
        <Input id="application-external-identifier" value={value} maxLength={128} disabled={disabled}
          inputMode={configuration.type === 'Text' ? 'text' : 'numeric'} aria-invalid={Boolean(error)}
          onChange={event => { setValue(event.target.value); setError(''); }} />
      </FormItem>
      <p className="text-sm text-secondary-color">El valor se guarda al guardar la Aplicación. No se toma del código interno ni del código general del Conector.</p>
      {readOnly && dirty && <p role="status" className="text-sm text-secondary-color">La edición está bloqueada. El borrador se conserva hasta que cierres esta ficha.</p>}
      {hasTechnicalAccesses && <p role="status" className="text-sm text-secondary-color">No se puede cambiar mientras la asociación tenga Roles o Permisos Técnicos, incluidos los inactivos.</p>}
    </FormSection>
  </PopoverModal>;
}
