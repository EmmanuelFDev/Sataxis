import { ApplicationTechnicalAccessList } from './ApplicationTechnicalAccessList';
import { FormItem, FormSection } from '@/shared/ui/FormLayout/FormLayout';
import { entityLabel, t, type AnyRecord } from '@/utils/display';
import { valueOf } from '../domain/businessApplicationModel';
import { technicalAccessResourceTypeOptions } from '@/shared/constants/technicalAccessResourceTypes';

export function ApplicationTechnicalPermissionsList({ applicationId, detail, connectorMap, technicalRoleMap, onAdd, onEdit, onDelete, readOnly = false }: {
  applicationId?: string;
  detail: { technicalPermissions: AnyRecord[]; technicalRolePermissions: AnyRecord[] };
  connectorMap: Map<string, AnyRecord>; technicalRoleMap: Map<string, AnyRecord>;
  onAdd: () => void; onEdit: (item: AnyRecord) => void; onToggleStatus: (item: AnyRecord) => void; onDelete: (item: AnyRecord) => void; readOnly?: boolean;
}) {
  return <ApplicationTechnicalAccessList applicationId={applicationId} kind="technicalpermissions" items={detail.technicalPermissions} label="Permisos Técnicos"
    subtitle="Recursos, conectores y operaciones de los Permisos Técnicos." addLabel="Agregar Permiso Técnico"
    readOnly={readOnly} onAdd={onAdd} onEdit={onEdit} onDelete={onDelete}
    secondaryText={permission => [valueOf(permission, 'code'), entityLabel(connectorMap.get(valueOf(permission, 'connectorId')))].filter(Boolean).join(' · ')}
    renderDetails={permission => {
      const resource = permission.resource as AnyRecord | undefined;
      const connector = connectorMap.get(valueOf(permission, 'connectorId'));
      const roles = detail.technicalRolePermissions.filter(link => valueOf(link, 'technicalPermissionId') === String(permission.id))
        .map(link => technicalRoleMap.get(valueOf(link, 'technicalRoleId'))).filter(Boolean) as AnyRecord[];
      return <FormSection cols={1}>
        <FormItem label="Código"><span>{valueOf(permission, 'code') || 'Sin código'}</span></FormItem>
        <FormItem label="Descripción"><span className="break-words">{valueOf(permission, 'description') || 'Sin descripción'}</span></FormItem>
        <FormItem label="Criticidad"><span>{t(valueOf(permission, 'criticality'))}</span></FormItem>
        <FormItem label="Recurso técnico"><span className="break-all">{resource ? entityLabel(resource) : 'Recurso no disponible'}<br />{valueOf(resource, 'externalReference')}<br />{valueOf(resource, 'resourcePath') || technicalAccessResourceTypeOptions.find(option => option.value === valueOf(resource, 'resourceType'))?.label}</span></FormItem>
        <FormItem label="Conector / ejecutor"><span>{connector ? entityLabel(connector) : 'Conector no disponible'}<br />{connector?.readOnlyMode ? 'Solo lectura' : 'Ejecución controlada'}</span></FormItem>
        <FormItem label="Roles Técnicos asociados"><span className="break-words">{roles.map(role => valueOf(role, 'name', 'code')).join(' · ') || 'Sin Rol Técnico asociado'}</span></FormItem>
      </FormSection>;
    }} />;
}
