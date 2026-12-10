import type { ApplicationConnectorLink } from '../domain/applicationConnectorConfiguration';
import { FormItem, FormSection } from '@/shared/ui/FormLayout/FormLayout';
import { CellTextStack } from '@/shared/ui/CellTextStack/CellTextStack';
import { Pill } from '@/shared/ui/Pill/Pill';
import { AnyRecord, t } from '../../../utils/display';
import { ApplicationTechnicalAccessList } from './ApplicationTechnicalAccessList';
import { ApplicationTechnicalPermissionsList } from './ApplicationTechnicalPermissionsList';

export interface AppDetail {
  application: AnyRecord;
  links: ApplicationConnectorLink[];
  technicalRoles: AnyRecord[];
  technicalPermissions: AnyRecord[];
  technicalRolePermissions: AnyRecord[];
  technicalRoleCompositions: AnyRecord[];
  persons: AnyRecord[];
}

function valueOf(record: AnyRecord | null | undefined, ...keys: string[]) {
  if (!record) return '';
  for (const key of keys) {
    const value = record[key] ?? record[key.charAt(0).toUpperCase() + key.slice(1)];
    if (value != null && String(value).trim()) return String(value);
  }
  return '';
}

function connectorKind(connector?: AnyRecord | null) {
  const text = [valueOf(connector, 'type'), valueOf(connector, 'name'), valueOf(connector, 'code')].join(' ').toLowerCase();
  if (text.includes('sql')) return 'SQL Server';
  if (text.includes('sap')) return 'SAP';
  if (/as.?400|ibm.?i/.test(text)) return 'AS/400';
  if (/active directory|ldap/.test(text)) return 'Active Directory';
  return valueOf(connector, 'type') || 'Genérico';
}

export function TechnicalRolesTab({ detail, technicalPermissionMap, technicalRoleMap, connectorMap, onAdd, onEdit, onDelete, readOnly = false }: { detail: AppDetail; technicalPermissionMap: Map<string, AnyRecord>; technicalRoleMap: Map<string, AnyRecord>; connectorMap: Map<string, AnyRecord>; onAdd: () => void; onEdit: (role: AnyRecord) => void; onToggleStatus: (role: AnyRecord) => void; onDelete: (role: AnyRecord) => void; readOnly?: boolean }) {
  function childRoles(role: AnyRecord) {
    const parentId = String(role.id ?? '');
    return detail.technicalRoleCompositions
      .filter(row => String(row.receivingTechnicalRoleId ?? row.ReceivingTechnicalRoleId ?? '') === parentId)
      .map(row => technicalRoleMap.get(String(row.contributingTechnicalRoleId ?? row.ContributingTechnicalRoleId ?? '')))
      .filter(Boolean) as AnyRecord[];
  }

  function effectivePermissions(role: AnyRecord) {
    const visitedRoles = new Set<string>();
    const collected = new Map<string, { permission: AnyRecord; inherited: boolean }>();
    const visit = (current: AnyRecord, inherited: boolean) => {
      const currentId = String(current.id ?? '');
      if (!currentId || visitedRoles.has(currentId)) return;
      visitedRoles.add(currentId);
      detail.technicalRolePermissions
        .filter(row => String(row.technicalRoleId ?? row.TechnicalRoleId ?? '') === currentId)
        .forEach(row => {
          const permission = technicalPermissionMap.get(String(row.technicalPermissionId ?? row.TechnicalPermissionId ?? ''));
          if (!permission) return;
          const technicalPermissionId = String(permission.id ?? '');
          if (!collected.has(technicalPermissionId)) collected.set(technicalPermissionId, { permission, inherited });
        });
      childRoles(current).forEach(child => visit(child, true));
    };
    visit(role, false);
    return Array.from(collected.values());
  }

  return <section className="flex flex-1 min-h-0 flex-col overflow-hidden">
    <ApplicationTechnicalAccessList applicationId={valueOf(detail.application, 'id')} kind="technicalroles" items={detail.technicalRoles} label="Roles Técnicos"
      subtitle="Roles, composición y permisos de la Aplicación." addLabel="Agregar Rol Técnico"
      readOnly={readOnly} onAdd={onAdd} onEdit={onEdit} onDelete={onDelete}
      secondaryText={role => [valueOf(role, 'code'), valueOf(role, 'description')].filter(Boolean).join(' · ')}
      renderDetails={role => <FormSection cols={1}>
        <FormItem label="Código"><span>{valueOf(role, 'code') || 'Sin código'}</span></FormItem>
        <FormItem label="Descripción"><span className="break-words">{valueOf(role, 'description') || 'Sin descripción'}</span></FormItem>
        <FormItem label="Roles incluidos"><span className="break-words">{childRoles(role).map(child => valueOf(child, 'name', 'code')).join(' · ') || 'Sin Roles incluidos'}</span></FormItem>
        <FormItem label="Criticidad"><Pill>{t(valueOf(role, 'criticality'))}</Pill></FormItem>
        <FormItem label="Permisos Técnicos"><div className="flex flex-col gap-2">{effectivePermissions(role).map(({ permission, inherited }) =>
          <CellTextStack key={String(permission.id)} primary={valueOf(permission, 'name', 'code')}
            secondary={`${connectorKind(connectorMap.get(valueOf(permission, 'connectorId')))} · ${inherited ? 'heredado' : 'directo'}`} />)}
          {effectivePermissions(role).length === 0 && <span>Sin permisos vinculados</span>}</div></FormItem>
      </FormSection>} />
  </section>;
}

export function TechnicalPermissionsTab({ detail, connectorMap, technicalRoleMap, onAdd, onEdit, onToggleStatus, onDelete, readOnly = false }: { detail: AppDetail; connectorMap: Map<string, AnyRecord>; technicalRoleMap: Map<string, AnyRecord>; onAdd: () => void; onEdit: (permission: AnyRecord) => void; onToggleStatus: (permission: AnyRecord) => void; onDelete: (permission: AnyRecord) => void; readOnly?: boolean }) {
  return <section className="flex flex-1 min-h-0 flex-col overflow-hidden">
    <ApplicationTechnicalPermissionsList applicationId={valueOf(detail.application, 'id')} detail={detail} connectorMap={connectorMap} technicalRoleMap={technicalRoleMap} readOnly={readOnly}
      onAdd={onAdd} onEdit={onEdit} onToggleStatus={onToggleStatus} onDelete={onDelete} />
  </section>;
}
