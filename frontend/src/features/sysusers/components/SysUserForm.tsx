import { useResourcePermission } from '@/features/auth/AuthContext';
import { useMemo, useState } from 'react';
import { Input } from '@/components/ui/input';
import { PasswordInput } from '@/shared/ui/PasswordInput';
import { CustomSelect } from '@/components/ui/selects/CustomSelect';
import { PersonSelect } from '@/features/persons/selectors/PersonSelect';
import { formatPersonFullName } from '@/features/persons/form/domain/personPresentation';
import { resolvePersonVisibleName } from '@/features/persons/domain/personName';
import { UserRound } from 'lucide-react';
import { UserCardIconBadge } from '@/components/svgIcon/svgIcon';
import { FormLayout } from '@/shared/ui/FormLayout';
import { SysGroupAssignmentSelector } from '@/features/sysgroups/selectors/SysGroupAssignmentSelector';
import { SysRoleAssignmentSelector } from '@/features/sysroles/selectors/SysRoleAssignmentSelector';
import { useSelectorItemMemory } from '@/shared/hooks/useSelectorItemMemory';
import type { ListSelectorItem } from '@/shared/ui/ItemListSelector/ListSelector';
import { entityNavigationTarget } from '@/shared/navigation/entityListNavigation';
import { OperationalAlerts } from '@/shared/ui/OperationalAlerts';
import { PageHeader } from '@/shared/ui/PageHeader/PageHeader';
import { useSplitLayout } from '@/shared/ui/SplitLayout/SplitLayoutContext';
import { Switch } from '@/shared/ui/Switch';
import { Tab, Tabs } from '@/shared/ui/Tabs/Tabs';
import type { SysUserEditableForm } from '../hooks/useSysUserForm';
import type { SysUser, SysUserFormDependencies, SysUserType } from '../domain/sysUserTypes';

type SysUserFormTab = 'general' | 'authentication' | 'groups' | 'roles';

const ERROR_FIELDS_BY_TAB = {
  general: ['username', 'displayName', 'email', 'personId', 'isActive'],
  authentication: ['userType', 'password', 'passwordConfirmation'],
  groups: ['sysGroupIds'],
  roles: ['sysRoleIds'],
} as const;

interface SysUserFormProps {
  form: SysUserEditableForm;
  dependencies: SysUserFormDependencies;
  item?: SysUser | null;
  disabled?: boolean;
}

function groupItems(dependencies: SysUserFormDependencies): ListSelectorItem[] {
  return dependencies.groups.filter(group => group.groupSource === 'Internal').map(group => ({
    id: group.id,
    name: group.name || group.code,
    secondaryText: [
      group.code,
      group.groupSource === 'ActiveDirectory'
        ? 'Active Directory'
        : 'Interno',
      !group.canManage ? `Administrado por ${group.source}` : '',
      !group.groupIsActive ? 'Inactivo' : '',
    ].filter(Boolean).join(' · '),
    disabled: !group.groupIsActive || !group.canManage,
    removalDisabled: !group.canManage,
    disabledReason: !group.canManage ? `La membresía es administrada por ${group.source}.` : !group.groupIsActive ? 'El grupo está inactivo.' : undefined,
    navigationTargets: [entityNavigationTarget('sysGroup', group.id)],
  }));
}

function roleItems(dependencies: SysUserFormDependencies): ListSelectorItem[] {
  return dependencies.roles.map(role => ({
    id: role.id,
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

export function SysUserForm({
  form,
  dependencies,
  item,
  disabled = false,
}: SysUserFormProps) {
  const [activeTab, setActiveTab] = useState<SysUserFormTab>('general');
  const [selectedPersonLabel, setSelectedPersonLabel] = useState(dependencies.selectedPersonLabel);
  const draft = form.formData;
  const locked = disabled || form.isSaving;
  const canAttributes = useResourcePermission('SysUser.UpdateAttributes');
  const canAuthentication = useResourcePermission('SysUser.UpdateAuthentication');
  const canAssignments = useResourcePermission('SysUser.UpdateSystemAssignments');
  const canActivate = useResourcePermission('SysUser.Activate');
  const canDeactivate = useResourcePermission('SysUser.Deactivate');
  const statusLocked = locked || (item?.isActive ? !canDeactivate : !canActivate);
  const attributesLocked = locked || (Boolean(item) && !canAttributes);
  const snapshot = form.assignmentSnapshot;
  const groups = useSelectorItemMemory(useMemo(() => groupItems(snapshot), [snapshot]));
  const roles = useSelectorItemMemory(useMemo(() => roleItems(snapshot), [snapshot]));
  const showPasswordFields = draft.userType === 'Internal' && (form.passwordRequired || draft.resetPassword);
  const passwordPolicy = dependencies.passwordPolicy;
  const passwordHint = `Entre ${passwordPolicy.minimumLength} y ${passwordPolicy.maximumLength} caracteres.`;

  const update = <K extends keyof typeof draft>(key: K, value: (typeof draft)[K]) => {
    form.setFormData(current => ({ ...current, [key]: value }));
  };

  const changeUserType = (userType: SysUserType) => {
    form.setFormData(current => ({
      ...current,
      userType,
      password: '',
      passwordConfirmation: '',
      resetPassword: false,
    }));
  };

  const splitLayout = useSplitLayout();
  const isFullscreen = splitLayout.isNavigatedView || splitLayout.isMaximized;
  const isCreate = !item;
  const title = isCreate
    ? 'Alta de usuario del sistema'
    : draft.username.trim() || draft.email.trim() || item?.username || item?.email || 'Usuario del sistema';

  return (
    <div className="flex flex-1 min-h-0 flex-col gap-3 w-full pt-0">
      {isFullscreen && (
        <div className="shrink-0 mb-2">
          <PageHeader
            BorderBottom={false}
            className="px-4"
            title={title}
            description="Administración de autenticación, identidades, grupos y roles de acceso a SATAxis."
            icon={
              <UserCardIconBadge
                icon={<UserRound size={20} />}
                textColor="text-[#5088f6] p-[1px]"
                bgColor="bg-[#e4eafd]"
              />
            }
          />
        </div>
      )}
      <Tabs
        value={activeTab}
        onValueChange={value => setActiveTab(value as SysUserFormTab)}
        validationErrors={form.fieldErrors}
        errorFieldsByTab={ERROR_FIELDS_BY_TAB}
        ariaLabel="Secciones del usuario del sistema"
        className="min-h-0"
        contentClassName={activeTab === 'groups' || activeTab === 'roles' ? 'overflow-hidden' : 'overflow-visible'}
      >
        <Tab name="general" label="Datos generales">
          <FormLayout>
            <FormLayout.Section
              cols={2}
            >
              <FormLayout.Item
                label="Usuario"
                required={draft.userType === 'ExternalAd'}
                htmlFor="sys-user-username"
                error={form.fieldErrors.username}
              >
                <Input
                  id="sys-user-username"
                  maxLength={256}
                  value={draft.username}
                  error={Boolean(form.fieldErrors.username)}
                  disabled={attributesLocked || Boolean(item?.isBootstrapUser)}
                  placeholder={draft.userType === 'ExternalAd' ? 'Nombre de cuenta AD, por ejemplo manuel' : 'Ej: manuel'}
                  onChange={event => update('username', event.target.value)}
                />
              </FormLayout.Item>
              <FormLayout.Item label="Identidad relacionada" htmlFor="sys-user-person" error={form.fieldErrors.personId}
                hint="Opcional. Al seleccionarla, se usan su nombre y correo.">
                <PersonSelect
                  id="sys-user-person"
                  value={draft.personId ?? ''}
                  selectedLabel={selectedPersonLabel}
                  placeholder="Sin identidad relacionada"
                  disabled={attributesLocked}
                  error={form.fieldErrors.personId}
                  onChange={(personId, person) => {
                    setSelectedPersonLabel(personId && person ? formatPersonFullName(person) : '');
                    form.setFormData(current => personId ? {
                      ...current, personId,
                      email: person?.email?.trim() ?? '',
                      displayName: resolvePersonVisibleName(person),
                    } : { ...current, personId: null });
                  }}
                />
              </FormLayout.Item>
            </FormLayout.Section>
            <FormLayout.Section cols={2} >
              <FormLayout.Item hint={draft.personId ? 'El nombre visible y el correo se editan en la ficha de la Identidad relacionada.' : undefined} label="Nombre visible" required htmlFor="sys-user-display-name" error={form.fieldErrors.displayName}>
                <Input id="sys-user-display-name" maxLength={256} value={draft.displayName}
                  readOnly={Boolean(draft.personId)} disabled={attributesLocked || draft.personId != null} error={Boolean(form.fieldErrors.displayName)}
                  onChange={event => update('displayName', event.target.value)} />
              </FormLayout.Item>
              <FormLayout.Item
                label="Correo"
                required
                htmlFor="sys-user-email"
                error={form.fieldErrors.email}
              >
                <Input
                  id="sys-user-email"
                  type="text"
                  inputMode="email"
                  autoComplete="email"
                  maxLength={320}
                  value={draft.email}
                  error={Boolean(form.fieldErrors.email)}
                  readOnly={Boolean(draft.personId)}
                  disabled={attributesLocked || draft.personId != null}
                  placeholder="usuario@empresa.com"
                  onChange={event => update('email', event.target.value)}
                />
              </FormLayout.Item>
            </FormLayout.Section>
            <FormLayout.Section cols={2}>
              <FormLayout.Item label="Estado" required htmlFor="sys-user-status" error={form.fieldErrors.isActive}>
                <CustomSelect
                  name="sys-user-status"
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

            <OperationalAlerts
              governedOperations={item?.governedOperations ?? []}
              pendingOperations={item?.pendingOperations}
            />
          </FormLayout>
        </Tab>

        <Tab name="authentication" label="Autenticación">
          <FormLayout>
            <FormLayout.Section
              title="Origen de autenticación"
              description="Definí el origen de autenticación del usuario."
              cols={2}
            >
              <FormLayout.Item label="Tipo de usuario" hint={draft.userType === 'ExternalAd' ? 'La contraseña se administra en Active Directory. No se almacenara credenciales.' : null} required htmlFor="sys-user-type" error={form.fieldErrors.userType}>
                <CustomSelect
                  name="sys-user-type"
                  size="full"
                  value={draft.userType}
                  disabled={locked || !canAuthentication}
                  options={[
                    { value: 'Internal', label: 'Interno del sistema' },
                    { value: 'ExternalAd', label: 'Externo Active Directory' },
                  ]}
                  onChange={event => changeUserType(event.target.value as SysUserType)}
                />
              </FormLayout.Item>
            </FormLayout.Section>

            {draft.userType === 'Internal' ? (
              <FormLayout.Section
              >
                {item && !form.passwordRequired && (
                  <Switch
                    checked={draft.resetPassword}
                    disabled={locked || !canAuthentication}
                    label="Restablecer contraseña"
                    description="Habilita la carga de una nueva contraseña local."
                    onCheckedChange={checked => form.setFormData(current => ({
                      ...current,
                      resetPassword: checked,
                      password: '',
                      passwordConfirmation: '',
                    }))}
                  />
                )}
                {showPasswordFields && (
                  <FormLayout.Grid cols={2}>
                    <FormLayout.Item label="Nueva contraseña" required htmlFor="sys-user-password" error={form.fieldErrors.password} hint={passwordHint}>
                      <PasswordInput
                        id="sys-user-password"
                        autoComplete="new-password"
                        placeholder="Contraseña"
                        maxLength={passwordPolicy.maximumLength}
                        value={draft.password}
                        error={Boolean(form.fieldErrors.password)}
                        disabled={locked || !canAuthentication}
                        onChange={event => update('password', event.target.value)}
                      />
                    </FormLayout.Item>
                    <FormLayout.Item label="Confirmar contraseña" required htmlFor="sys-user-password-confirmation" error={form.fieldErrors.passwordConfirmation}>
                      <PasswordInput
                        id="sys-user-password-confirmation"
                        placeholder="Repetir contraseña"
                        autoComplete="new-password"
                        maxLength={passwordPolicy.maximumLength}
                        value={draft.passwordConfirmation}
                        error={Boolean(form.fieldErrors.passwordConfirmation)}
                        disabled={locked || !canAuthentication}
                        onChange={event => update('passwordConfirmation', event.target.value)}
                      />
                    </FormLayout.Item>
                  </FormLayout.Grid>
                )}
              </FormLayout.Section>
            ) : (
              <></>
            )}
          </FormLayout>
        </Tab>

        <Tab name="groups" label={`Grupos`}>
          <SysGroupAssignmentSelector
            internalOnly
            selectedItems={groups.items}
            onRememberItems={groups.rememberItems}
            selectedIds={draft.sysGroupIds}
            onSelectionChange={ids => update('sysGroupIds', ids)}
            readOnly={locked || !canAssignments}
            label="Grupos internos de acceso del sistema"
            subtitle="Estos grupos se asignan en SATAxis. Los grupos AD se leen al ingresar y se suman a los internos."
          />
        </Tab>

        <Tab name="roles" label={`Roles`}>
          <SysRoleAssignmentSelector
            selectedItems={roles.items}
            onRememberItems={roles.rememberItems}
            selectedIds={draft.sysRoleIds}
            onSelectionChange={ids => update('sysRoleIds', ids)}
            readOnly={locked || !canAssignments}
            label="Roles directos"
            subtitle="La asignación bootstrap obligatoria se muestra como protegida y no puede quitarse."
          />
        </Tab>
      </Tabs>
    </div>
  );
}
