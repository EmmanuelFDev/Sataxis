import { useResourcePermission } from '@/features/auth/AuthContext';
import { useMemo, useState } from 'react';
import { UsersRound } from 'lucide-react';
import { UserCardIconBadge } from '@/components/svgIcon/svgIcon';
import { Input } from '@/components/ui/input';
import { CustomSelect } from '@/components/ui/selects/CustomSelect';
import { Textarea } from '@/components/ui/textarea';
import { FormLayout } from '@/shared/ui/FormLayout';
import { SysUserAssignmentSelector } from '@/features/sysusers/selectors/SysUserAssignmentSelector';
import { SysRoleAssignmentSelector } from '@/features/sysroles/selectors/SysRoleAssignmentSelector';
import { sysUserAssignmentItem } from '@/features/sysusers/domain/sysSecurityAssignmentPresentation';
import { useSelectorItemMemory } from '@/shared/hooks/useSelectorItemMemory';
import type { ListSelectorItem } from '@/shared/ui/ItemListSelector/ListSelector';
import { entityNavigationTarget } from '@/shared/navigation/entityListNavigation';
import { OperationalAlerts } from '@/shared/ui/OperationalAlerts';
import { PageHeader } from '@/shared/ui/PageHeader/PageHeader';
import { useSplitLayout } from '@/shared/ui/SplitLayout/SplitLayoutContext';
import { Tab, Tabs } from '@/shared/ui/Tabs/Tabs';
import type { SysGroupEditableForm } from '../hooks/useSysGroupForm';
import type {
  SysGroup,
  SysGroupFormDependencies,
  SysGroupSource,
} from '../sysGroupTypes';

type SysGroupFormTab = 'general' | 'roles' | 'users';

const ERROR_FIELDS_BY_TAB = {
  general: [
    'code',
    'name',
    'description',
    'groupSource',
    'externalAccountName',
    'isActive',
  ],
  roles: ['sysRoleIds'],
  users: ['sysUserIds'],
} as const;

function roleItems(dependencies: SysGroupFormDependencies): ListSelectorItem[] {
  return dependencies.roles.map(role => ({
    id: String(role.id),
    name: role.name || role.code,
    secondaryText: [
      role.code,
      role.isSystemAssignment ? 'Asignación obligatoria' : role.isSystemRole ? 'Rol de sistema' : '',
      !role.roleIsActive ? 'Inactivo' : '',
    ].filter(Boolean).join(' · '),
    disabled: !role.roleIsActive || role.isSystemAssignment,
    removalDisabled: role.isSystemAssignment,
    disabledReason: role.isSystemAssignment ? 'Asignación protegida' : !role.roleIsActive ? 'El rol está inactivo.' : undefined,
    navigationTargets: [entityNavigationTarget('sysRole', role.id)],
  }));
}

export function SysGroupForm({
  form,
  item,
  disabled = false,
}: {
  form: SysGroupEditableForm;
  dependencies: SysGroupFormDependencies;
  item?: SysGroup | null;
  disabled?: boolean;
}) {
  const [activeTab, setActiveTab] = useState<SysGroupFormTab>('general');
  const draft = form.formData;
  const locked = disabled || form.isSaving;
  const canAttributes = useResourcePermission('SysGroup.UpdateAttributes');
  const canGroupRoles = useResourcePermission('SysGroup.UpdateSystemRoles');
  const canAssignments = useResourcePermission('SysUser.UpdateSystemAssignments');
  const canActivate = useResourcePermission('SysGroup.Activate');
  const canDeactivate = useResourcePermission('SysGroup.Deactivate');
  const statusLocked = locked || (item?.isActive ? !canDeactivate : !canActivate);
  const attributesLocked = locked || (Boolean(item) && !canAttributes);
  const roles = useSelectorItemMemory(useMemo(() => roleItems(form.roleSnapshot), [form.roleSnapshot]));
  const users = useSelectorItemMemory(useMemo(() => (form.assignmentSnapshot?.assignedUsers ?? []).map(sysUserAssignmentItem), [form.assignmentSnapshot]));
  const splitLayout = useSplitLayout();
  const isFullscreen = splitLayout.isNavigatedView || splitLayout.isMaximized;
  const title = item
    ? draft.name.trim() || item.name || item.code
    : 'Alta de grupo de acceso';

  const update = <K extends keyof typeof draft>(key: K, value: (typeof draft)[K]) => {
    form.setFormData(current => ({ ...current, [key]: value }));
  };

  return (
    <div className="flex min-h-0 w-full flex-1 flex-col gap-3 pt-0">
      {isFullscreen && (
        <div className="mb-2 shrink-0">
          <PageHeader
            BorderBottom={false}
            className="px-4"
            title={title}
            description="Administración del origen del grupo y de sus roles de acceso a SATAxis."
            icon={<UserCardIconBadge icon={<UsersRound size={20} />} textColor="text-[#5088f6] p-[1px]" bgColor="bg-[#e4eafd]" />}
          />
        </div>
      )}
      <Tabs
        value={activeTab}
        onValueChange={value => setActiveTab(value as SysGroupFormTab)}
        validationErrors={form.fieldErrors}
        errorFieldsByTab={ERROR_FIELDS_BY_TAB}
        ariaLabel="Secciones del grupo de acceso"
        className="min-h-0"
        contentClassName={activeTab !== 'general' ? 'overflow-hidden' : 'overflow-visible'}
      >
        <Tab name="general" label="Datos generales">
          <FormLayout>
            <FormLayout.Section cols={2}>
              <FormLayout.Item label="Código" required htmlFor="sys-group-code" error={form.fieldErrors.code}>
                <Input
                  id="sys-group-code"
                  maxLength={128}
                  value={draft.code}
                  error={Boolean(form.fieldErrors.code)}
                  disabled={attributesLocked || Boolean(item?.isSystemGroup)}
                  placeholder="Ej: ACCESS_AUDITORS"
                  onChange={event => update('code', event.target.value)}
                />
              </FormLayout.Item>
              <FormLayout.Item label="Nombre" required htmlFor="sys-group-name" error={form.fieldErrors.name}>
                <Input
                  id="sys-group-name"
                  maxLength={256}
                  value={draft.name}
                  error={Boolean(form.fieldErrors.name)}
                  disabled={attributesLocked}
                  placeholder="Nombre visible del grupo"
                  onChange={event => update('name', event.target.value)}
                />
              </FormLayout.Item>
              <FormLayout.Item label="Origen" required htmlFor="sys-group-source" error={form.fieldErrors.groupSource}>
                <CustomSelect
                  name="sys-group-source"
                  size="full"
                  value={draft.groupSource}
                  disabled={attributesLocked}
                  options={[
                    { value: 'Internal', label: 'Interno del sistema' },
                    { value: 'ActiveDirectory', label: 'Active Directory' },
                  ]}
                  onChange={event => {
                    const source = event.target.value as SysGroupSource;
                    form.setFormData(current => ({
                      ...current, groupSource: source,
                      externalAccountName: source === 'Internal' ? '' : current.externalAccountName
                    }));
                  }}
                />
              </FormLayout.Item>
              <FormLayout.Item label="Estado" required htmlFor="sys-group-status" error={form.fieldErrors.isActive}>
                <CustomSelect
                  name="sys-group-status"
                  size="full"
                  value={draft.isActive ? 'active' : 'inactive'}
                  disabled={statusLocked}
                  error={form.fieldErrors.isActive}
                  options={[
                    { value: 'active', label: 'Activo' },
                    { value: 'inactive', label: 'Inactivo' },
                  ]}
                  onChange={event => update('isActive', event.target.value === 'active')}
                />
              </FormLayout.Item>
            </FormLayout.Section>

            <FormLayout.Item label="Descripción" htmlFor="sys-group-description" error={form.fieldErrors.description}>
              <Textarea
                id="sys-group-description"
                rows={3}
                value={draft.description}
                disabled={attributesLocked}
                placeholder="Propósito y alcance del grupo"
                onChange={event => update('description', event.target.value)}
              />
            </FormLayout.Item>

            {draft.groupSource === 'ActiveDirectory' && (
              <FormLayout.Section
                title="Vinculación con Active Directory"
                description="Nombre de cuenta (sAMAccountName) del grupo en el Directorio externo global. Las pertenencias se leen desde AD al ingresar."
                cols={2}
              >
                <FormLayout.Item label="Nombre de cuenta del grupo AD" required htmlFor="sys-group-ad-account" error={form.fieldErrors.externalAccountName}>
                  <Input id="sys-group-ad-account" maxLength={256} value={draft.externalAccountName}
                    error={Boolean(form.fieldErrors.externalAccountName)} disabled={attributesLocked} placeholder="SATAXIS_AUDITORES"
                    onChange={event => update('externalAccountName', event.target.value)} />
                </FormLayout.Item>
              </FormLayout.Section>
            )}

            {item?.isSystemGroup && (
              <div className="rounded-lg border border-soft bg-gray-50/70 px-3 py-3 text-sm text-secondary-color">
                Grupo protegido del sistema. El código y la eliminación no pueden modificarse.
              </div>
            )}
            <OperationalAlerts
              governedOperations={item?.governedOperations ?? []}
              pendingOperations={item?.pendingOperations}
            />
          </FormLayout>
        </Tab>

        <Tab name="roles" label="Roles">
          <SysRoleAssignmentSelector
            selectedItems={roles.items}
            onRememberItems={roles.rememberItems}
            selectedIds={draft.sysRoleIds.map(String)}
            onSelectionChange={ids => update('sysRoleIds', ids)}
            readOnly={locked || !canGroupRoles}
            label="Roles de acceso del sistema"
            subtitle="Las asignaciones obligatorias se muestran protegidas y no pueden quitarse."
          />
        </Tab>
        <Tab name="users" label="Usuarios">
          <SysUserAssignmentSelector
            selectedItems={users.items}
            onRememberItems={users.rememberItems}
            selectedIds={draft.sysUserIds}
            onSelectionChange={ids => update('sysUserIds', ids)}
            readOnly={locked || !canAssignments || draft.groupSource === 'ActiveDirectory'}
            label="Usuarios del Grupo"
            subtitle={draft.groupSource === 'ActiveDirectory'
              ? 'Las membresías se administran en Active Directory y se leen al ingresar.'
              : 'Marcá los Usuarios y usá los botones centrales. Los cambios se aplican al Guardar.'}
          />
        </Tab>
      </Tabs>
    </div>
  );
}
