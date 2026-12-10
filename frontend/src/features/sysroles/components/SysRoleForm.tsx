import { useResourcePermission } from '@/features/auth/AuthContext';
import { useMemo, useState } from 'react';
import { ShieldCheck } from 'lucide-react';
import { UserCardIconBadge } from '@/components/svgIcon/svgIcon';
import { Input } from '@/components/ui/input';
import { CustomSelect } from '@/components/ui/selects/CustomSelect';
import { Textarea } from '@/components/ui/textarea';
import { FormLayout } from '@/shared/ui/FormLayout';
// import { StaticSearchInput } from '@/shared/ui/Inputs/StaticSearchInput';
import { OperationalAlerts } from '@/shared/ui/OperationalAlerts';
import { PageHeader } from '@/shared/ui/PageHeader/PageHeader';
import { useSplitLayout } from '@/shared/ui/SplitLayout/SplitLayoutContext';
import { Tab, Tabs } from '@/shared/ui/Tabs/Tabs';
import { useSelectorItemMemory } from '@/shared/hooks/useSelectorItemMemory';
// import { normalizeSearchText } from '@/shared/utils/textSearch';
import { SysUserAssignmentSelector } from '@/features/sysusers/selectors/SysUserAssignmentSelector';
import { SysGroupAssignmentSelector } from '@/features/sysgroups/selectors/SysGroupAssignmentSelector';
import { sysRoleGroupItem, sysUserAssignmentItem } from '@/features/sysusers/domain/sysSecurityAssignmentPresentation';
import type { SysRoleEditableForm } from '../hooks/useSysRoleForm';
import {
  // setMenuPermissionAction,
  // sysRoleGroupOptions,
  // SYS_MENU_OPTIONS,
  // type SysMenuPermission,
  // type SysRoleAction,
  type SysRoleRow,
} from '../sysRolesModel';
// import { SysRolePermissionsTable, type SysMenuDisplayMode, type SysMenuViewFilter } from './SysRolePermissionsTable';
import { SysRoleResourcePermissions } from './SysRoleResourcePermissions';

type SysRoleFormTab = 'general' | 'permissions' | 'users' | 'groups'; // | 'menu'
const ERROR_FIELDS_BY_TAB = {
  general: ['code', 'name', 'description', 'isActive'],
  permissions: ['resourcePermissionKeys'],
  // menu: ['permissions'],
  users: ['sysUserIds'],
  groups: ['sysGroupIds'],
} as const;

export function SysRoleForm({ form, item, disabled = false }: {
  form: SysRoleEditableForm;
  item?: SysRoleRow | null;
  disabled?: boolean;
}) {
  const [activeTab, setActiveTab] = useState<SysRoleFormTab>('general');
  // const [groupFilter, setGroupFilter] = useState('Todos');
  // const [menuSearch, setMenuSearch] = useState('');
  // const [menuViewFilter, setMenuViewFilter] = useState<SysMenuViewFilter>('all');
  // const [menuDisplayMode, setMenuDisplayMode] = useState<SysMenuDisplayMode>('compact');
  const splitLayout = useSplitLayout();
  const draft = form.formData;
  const locked = disabled || form.isSaving;
  const canAttributes = useResourcePermission('SysRole.UpdateAttributes');
  const canPermissions = useResourcePermission('SysRole.UpdateSystemPermissions');
  const canAssignments = useResourcePermission('SysUser.UpdateSystemAssignments');
  const canGroupRoles = useResourcePermission('SysGroup.UpdateSystemRoles');
  const canActivate = useResourcePermission('SysRole.Activate');
  const canDeactivate = useResourcePermission('SysRole.Deactivate');
  const statusLocked = locked || (item?.isActive ? !canDeactivate : !canActivate);
  const attributesLocked = locked || (Boolean(item) && !canAttributes);
  const users = useSelectorItemMemory(useMemo(() => (form.assignmentSnapshot?.assignedUsers ?? []).map(sysUserAssignmentItem), [form.assignmentSnapshot]));
  const groups = useSelectorItemMemory(useMemo(() => (form.assignmentSnapshot?.assignedGroups ?? []).map(sysRoleGroupItem), [form.assignmentSnapshot]));
  const isFullscreen = splitLayout.isNavigatedView || splitLayout.isMaximized;
  // const grouped = useMemo(sysRoleGroupOptions, []);
  // const groupNames = useMemo(() => ['Todos', ...Object.keys(grouped)], [grouped]);
  // const visibleOptions = useMemo(() => {
  //   const normalizedSearch = normalizeSearchText(menuSearch);
  //   const terms = normalizedSearch.split(/\s+/).filter(Boolean);
  //   return SYS_MENU_OPTIONS.filter(option => {
  //     if (groupFilter !== 'Todos' && option.group !== groupFilter) return false;
  //     if (!normalizedSearch) return true;
  //     const searchableText = normalizeSearchText(`${option.group} ${option.label}`);
  //     return terms.every(term => searchableText.includes(term));
  //   });
  // }, [groupFilter, menuSearch]);
  const title = item ? draft.name.trim() || item.name || item.code : 'Alta de rol de acceso';

  const update = <K extends keyof typeof draft>(key: K, value: (typeof draft)[K]) => {
    form.setFormData(current => ({ ...current, [key]: value }));
  };
  // const setPermissions = (updater: (current: SysMenuPermission[]) => SysMenuPermission[]) => {
  //   form.setFormData(current => ({ ...current, permissions: updater(current.permissions) }));
  // };
  // const updatePermission = (menuKey: string, action: SysRoleAction, value: boolean) => {
  //   setPermissions(current => current.map(permission => permission.menuKey === menuKey
  //     ? setMenuPermissionAction(permission, action, value)
  //     : permission));
  // };

  return (
    <div className="flex min-h-0 w-full flex-1 flex-col gap-3 pt-0">
      {isFullscreen && (
        <div className="mb-2 shrink-0">
          <PageHeader
            BorderBottom={false}
            className="px-4"
            title={title}
            description="Permisos, opciones de menú y asignaciones del rol de acceso."
            icon={<UserCardIconBadge icon={<ShieldCheck size={20} />} textColor="text-[#5088f6] p-[1px]" bgColor="bg-[#e4eafd]" />}
          />
        </div>
      )}
      <Tabs
        value={activeTab}
        onValueChange={value => setActiveTab(value as SysRoleFormTab)}
        validationErrors={form.fieldErrors}
        errorFieldsByTab={ERROR_FIELDS_BY_TAB}
        ariaLabel="Secciones del rol de acceso"
        className="min-h-0"
        contentClassName={activeTab !== 'general' ? 'overflow-hidden' : 'overflow-y-auto overflow-x-hidden sataxis-custom-scrollbar'}
      >
        <Tab name="general" label="Datos generales">
          <FormLayout>
            <FormLayout.Section cols={2}>
              <FormLayout.Item label="Código" required htmlFor="sys-role-code" error={form.fieldErrors.code}>
                <Input id="sys-role-code" maxLength={128} value={draft.code} error={Boolean(form.fieldErrors.code)} disabled={attributesLocked || Boolean(item?.isSystemRole)} placeholder="Ej: ACCESS_AUDITOR" onChange={event => update('code', event.target.value)} />
              </FormLayout.Item>
              <FormLayout.Item label="Nombre" required htmlFor="sys-role-name" error={form.fieldErrors.name}>
                <Input id="sys-role-name" maxLength={256} value={draft.name} error={Boolean(form.fieldErrors.name)} disabled={attributesLocked} placeholder="Nombre visible del rol" onChange={event => update('name', event.target.value)} />
              </FormLayout.Item>
            </FormLayout.Section>
            <FormLayout.Item label="Descripción" htmlFor="sys-role-description" error={form.fieldErrors.description}>
              <Textarea id="sys-role-description" rows={3} value={draft.description} disabled={attributesLocked} placeholder="Propósito y alcance del rol" onChange={event => update('description', event.target.value)} />
            </FormLayout.Item>
            <FormLayout.Item label="Estado" required htmlFor="sys-role-status" error={form.fieldErrors.isActive}>
              <CustomSelect
                name="sys-role-status"
                size="full"
                value={draft.isActive ? 'active' : 'inactive'}
                disabled={statusLocked || item?.code.toUpperCase() === 'SUPER_ADMIN'}
                error={form.fieldErrors.isActive}
                options={[
                  { value: 'active', label: 'Activo' },
                  { value: 'inactive', label: 'Inactivo' },
                ]}
                onChange={event => update('isActive', event.target.value === 'active')}
              />
            </FormLayout.Item>
            {item?.isSystemRole && <div className="rounded-lg border border-soft bg-gray-50/70 px-3 py-3 text-sm text-secondary-color">Rol protegido del sistema. El código y la eliminación no pueden modificarse.</div>}
            <OperationalAlerts
              governedOperations={item?.governedOperations ?? []}
              pendingOperations={item?.pendingOperations}
            />
          </FormLayout>
        </Tab>

        <Tab name="permissions" label="Permisos">
          <SysRoleResourcePermissions selectedKeys={draft.resourcePermissionKeys} readOnly={locked || !canPermissions}
            protectRecovery={item?.code.toUpperCase() === 'SUPER_ADMIN'}
            onChange={keys => update('resourcePermissionKeys', keys)} />
        </Tab>
        {/* Tab Menú comentado temporalmente por redundancia con Permisos por recurso
        <Tab name="menu" label="Menú">
          <div className="flex min-h-0 flex-1 flex-col gap-3 select-none">
            <FormLayout.Header
              title="Opciones de menú"
              subtitle="Define que opciones del menu podra ver y acceder el rol."
              className="shrink-0"
            />
            <div className="flex shrink-0 flex-wrap items-end gap-3">
              <FormLayout.Item label="Buscar" htmlFor="sys-role-menu-search" className="min-w-48 flex-1">
                <StaticSearchInput
                  id="sys-role-menu-search"
                  value={menuSearch}
                  placeholder="Buscar opción de menú…"
                  onSearchChange={setMenuSearch}
                  debounceMs={0}
                  maxLength={200}
                />
              </FormLayout.Item>
              <div className="flex min-w-44 flex-col gap-1">
                <span className="text-xs font-medium text-primary-color">Grupo</span>
                <CustomSelect name="sys-role-permission-group" size="full" value={groupFilter} disabled={locked} options={groupNames.map(group => ({ value: group, label: group }))} onChange={event => setGroupFilter(event.target.value)} />
              </div>
              <div className="flex min-w-44 flex-col gap-1">
                <span className="text-xs font-medium text-primary-color">Mostrar</span>
                <CustomSelect
                  name="sys-role-menu-view-filter"
                  ariaLabel="Mostrar"
                  size="full"
                  value={menuViewFilter}
                  options={[
                    { value: 'all', label: 'Todos' },
                    { value: 'selected', label: 'Seleccionados' },
                    { value: 'available', label: 'Sin seleccionar' },
                  ]}
                  onChange={event => setMenuViewFilter(event.target.value as SysMenuViewFilter)}
                />
              </div>
              <div className="flex min-w-36 flex-col gap-1">
                <span className="text-xs font-medium text-primary-color">Vista</span>
                <CustomSelect
                  name="sys-role-menu-display-mode"
                  ariaLabel="Vista"
                  size="full"
                  value={menuDisplayMode}
                  options={[
                    { value: 'compact', label: 'Compacta' },
                    { value: 'expanded', label: 'Expandida' },
                  ]}
                  onChange={event => setMenuDisplayMode(event.target.value as SysMenuDisplayMode)}
                />
              </div>
            </div>
            <SysRolePermissionsTable
              options={visibleOptions}
              permissions={draft.permissions}
              readonly={locked || !canPermissions}
              viewFilter={menuViewFilter}
              displayMode={menuDisplayMode}
              hasSearch={menuSearch.trim().length > 0}
              onChange={updatePermission}
            />
          </div>
        </Tab>
        */}
        <Tab name="users" label="Usuarios">
          <SysUserAssignmentSelector selectedIds={draft.sysUserIds} selectedItems={users.items} onRememberItems={users.rememberItems}
            onSelectionChange={ids => update('sysUserIds', [...ids].sort())} readOnly={locked || !canAssignments} label="Usuarios con asignación directa"
            subtitle="Marcá los Usuarios y usá los botones centrales. Los cambios se aplican al Guardar." maxHeight="auto" />
        </Tab>
        <Tab name="groups" label="Grupos">
          <SysGroupAssignmentSelector selectedIds={draft.sysGroupIds} selectedItems={groups.items} onRememberItems={groups.rememberItems}
            onSelectionChange={ids => update('sysGroupIds', [...ids].sort())} readOnly={locked || !canGroupRoles} label="Grupos con este Rol"
            subtitle="Las asignaciones obligatorias permanecen protegidas. Los cambios se aplican al Guardar." maxHeight="auto" />
        </Tab>
      </Tabs>
    </div>
  );
}
