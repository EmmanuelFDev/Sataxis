import { Input } from '@/components/ui/input';
import { Button } from '@/components/ui/button';
import { FormGrid, FormItem } from '@/shared/ui/FormLayout/FormLayout';
import type { TechnicalAccessResourceDefinition } from '../functionalAccessTypes';
import { sqlAccessReferenceHint } from './TechnicalAccessDefinitionFields';
import { useState } from 'react';
import { Switch } from '@/shared/ui/Switch';
import { emptyTechnicalAccessResource } from '../functionalAccessModel';
import { defaultTechnicalAccessResourceType } from '@/shared/constants/technicalAccessResourceTypes';
import { TechnicalAccessResourceSelect } from './TechnicalAccessResourceSelect';
import type { EntityId } from '@/shared/entityId';

export function TechnicalAccessTargetFields({
  connectorType,
  connectorId,
  businessApplicationId,
  action,
  resource,
  error,
  disabled = false,
  onChange,
}: {
  connectorType: string;
  connectorId?: EntityId | null;
  businessApplicationId?: EntityId | null;
  disabled?: boolean;
  action: string;
  resource: TechnicalAccessResourceDefinition;
  error?: string;
  onChange: (resource: TechnicalAccessResourceDefinition) => void;
}) {
  const [selectExisting, setSelectExisting] = useState(false);
  const readOnly = selectExisting || Boolean(resource.id);
  if (!action) return null;
  const ad = connectorType === 'ActiveDirectoryLdap';
  const sql = connectorType === 'SqlServer' || connectorType === 'GenericOdbc';
  const label = ad ? 'Grupo de Active Directory (sAMAccountName)' : 'Referencia externa del acceso';
  const resetResource = () => {
    onChange({
      ...emptyTechnicalAccessResource(), resourceType: defaultTechnicalAccessResourceType(action),
      externalReferenceType: ad ? 'SamAccountName' : action
    });
  };
  const changeResourceMode = (next: boolean) => {
    setSelectExisting(next);
    if (!next || !resource.id) resetResource();
  };
  return <FormGrid cols={2}>
    <div className="col-span-full flex flex-col gap-3">
      {resource.id && <div className="flex flex-col gap-1">
        <Button type="button" variant="outline" size="sm" disabled={disabled}
          onClick={() => { setSelectExisting(false); resetResource(); }}>Cambiar recurso</Button>
        <p className="text-xs text-secondary-color">El recurso anterior conserva su definición. Puede seleccionar o definir otro; sólo se permite corregir el destino cuando no hay evidencia física ni trabajos sin resolver.</p>
      </div>}
      <Switch
        id="technical-access-reuse-resource-switch"
        aria-label="Reutilizar recurso existente"
        label="Reutilizar recurso existente"
        description={<span className="text-xs text-secondary-color">Permite vincular un recurso existente en las Aplicaciones de esta Conexión.</span>}
        checked={selectExisting}
        disabled={disabled}
        onCheckedChange={changeResourceMode}
      />
      {selectExisting && <TechnicalAccessResourceSelect connectorId={connectorId} businessApplicationId={businessApplicationId}
        action={action} value={resource.id} selectedOption={resource} disabled={disabled} error={error}
        onChange={(_id, selected) => {
          if (selected) onChange(selected);
          else resetResource();
        }} />}
    </div>
    <FormItem label={label} required error={error}
      hint={ad ? 'Nombre exacto del grupo en Active Directory (sAMAccountName). El SID y el DN se resuelven automáticamente.' : sql ? sqlAccessReferenceHint(action) : 'Código o ID que identifica el acceso en el sistema externo.'}>
      <Input aria-label={label} aria-invalid={Boolean(error)} value={resource.externalReference} readOnly={readOnly} disabled={disabled} onChange={event => onChange({
        ...resource, externalReference: event.target.value, externalReferenceType: ad ? 'SamAccountName' : action,
      })} />
    </FormItem>
    {sql && action === 'SqlCustomCommand' && <FormItem label="Ámbito del acceso"
      hint="Opcional. Distingue el mismo código en destinos diferentes, por ejemplo SUCURSAL_01 y SUCURSAL_02. Todas las operaciones deben filtrar por @ResourceExternalScope; el inventario debe devolver ExternalScope. Vacío significa acceso sin ámbito.">
      <Input aria-label="Ámbito del acceso" value={resource.externalScope} maxLength={256} readOnly={readOnly} disabled={disabled}
        placeholder="Ej.: SUCURSAL_01" onChange={event => onChange({ ...resource, externalScope: event.target.value })} />
    </FormItem>}
  </FormGrid>;
}
