import type { Dispatch, SetStateAction } from 'react';
import { Layers, ShieldCheck } from 'lucide-react';
import { CustomSelect } from '@/components/ui/selects/CustomSelect';
import { TechnicalPermissionSelect } from '@/features/catalog/TechnicalPermissionSelect';
import { TechnicalRoleSelect } from '@/features/catalog/TechnicalRoleSelect';
import { useTechnicalAccessSelectedItem } from '@/features/catalog/useTechnicalAccessSelectedItem';
import { FormLayout } from '@/shared/ui/FormLayout';
import { SingleSelectCombobox } from '@/shared/ui/SingleSelectCombobox';
import { SplitLayoutContext } from '@/shared/ui/SplitLayout/SplitLayoutContext';
import { Switch } from '@/shared/ui/Switch';
import { Tab, Tabs } from '@/shared/ui/Tabs/Tabs';
import { t } from '@/utils/display';
import {
  accessGovernancePolicyCatalogLabel,
  accessGovernancePolicyCriticalityOptions,
  type AccessGovernancePolicyCriticality,
  type AccessGovernancePolicyDraft,
} from '../domain/accessGovernancePolicyModel';
import {
  selectAccessGovernanceTarget,
  updateAccessGovernanceScope,
  type AccessGovernanceScopeFields,
} from '../domain/accessGovernancePolicyScope';
import type { AccessGovernancePolicyCatalogs } from '../hooks/useAccessGovernancePolicyCatalogs';

interface AccessGovernancePolicyScopeTabProps {
  draft: AccessGovernancePolicyDraft;
  setDraft: Dispatch<SetStateAction<AccessGovernancePolicyDraft>>;
  fieldErrors: Record<string, string>;
  catalogs: AccessGovernancePolicyCatalogs;
  disabled: boolean;
}

const SCOPE_ERRORS_BY_TAB = {
  filters: ['technicalPlatformId', 'businessApplicationId', 'connectorType', 'connectorId', 'minimumCriticality'],
  specific: ['technicalAction', 'technicalRoleId', 'technicalPermissionId'],
} as const;

export const scopeErrorFields = [
  'appliesToGrant', 'appliesToRevoke', ...SCOPE_ERRORS_BY_TAB.filters, ...SCOPE_ERRORS_BY_TAB.specific,
];

export function AccessGovernancePolicyScopeTab({
  draft, setDraft, fieldErrors, catalogs, disabled,
}: AccessGovernancePolicyScopeTabProps) {
  const selectedTarget = useTechnicalAccessSelectedItem(
    draft.technicalRoleId ? 'technicalroles' : 'technicalpermissions',
    draft.technicalRoleId || draft.technicalPermissionId,
  );
  const filtersDisabled = disabled || catalogs.isLoading || selectedTarget.isLoading;
  const updateScope = (changes: Partial<AccessGovernanceScopeFields>) => {
    setDraft(current => updateAccessGovernanceScope(current, changes, catalogs, selectedTarget.data));
  };
  const technicalScope = {
    technicalPlatformId: draft.technicalPlatformId || null,
    businessApplicationId: draft.businessApplicationId || null,
    connectorType: draft.connectorType || null,
    connectorId: draft.connectorId || null,
    minimumCriticality: draft.minimumCriticality || null,
  };
  const technicalActions = draft.technicalAction && !catalogs.technicalActions.includes(draft.technicalAction)
    ? [draft.technicalAction, ...catalogs.technicalActions]
    : catalogs.technicalActions;

  return (
    <FormLayout className="flex-1 min-h-0 overflow-y-auto overflow-x-hidden sataxis-custom-scrollbar">
      <FormLayout.Section cols={2}>
        <FormLayout.Item error={fieldErrors.appliesToGrant}>
          <Switch
            label="Otorgamiento de acceso"
            description="Aplica cuando se asigna un Rol o Permiso Técnico."
            checked={draft.appliesToGrant}
            disabled={disabled}
            onCheckedChange={appliesToGrant => setDraft(current => ({ ...current, appliesToGrant }))}
          />
        </FormLayout.Item>
        <FormLayout.Item error={fieldErrors.appliesToRevoke}>
          <Switch
            label="Revocación de acceso"
            description="Aplica cuando se retira un Rol o Permiso Técnico."
            checked={draft.appliesToRevoke}
            disabled={disabled}
            onCheckedChange={appliesToRevoke => setDraft(current => ({ ...current, appliesToRevoke }))}
          />
        </FormLayout.Item>
      </FormLayout.Section>

      <SplitLayoutContext.Provider value={null}>
        <Tabs
          defaultValue="filters"
          ariaLabel="Secciones de alcance"
          validationErrors={fieldErrors}
          errorFieldsByTab={SCOPE_ERRORS_BY_TAB}
          className="flex-none"
          contentClassName="flex-none h-auto overflow-visible"
        >
          <Tab name="filters" label="Filtros generales" icon={Layers}>
            <FormLayout.Section cols={2}>
              <FormLayout.Item label="Plataforma técnica" error={fieldErrors.technicalPlatformId}>
                <SingleSelectCombobox
                  title="Plataforma técnica"
                  value={draft.technicalPlatformId}
                  disabled={filtersDisabled}
                  isLoading={catalogs.isLoading}
                  error={fieldErrors.technicalPlatformId}
                  searchPlaceholder="Buscar plataforma técnica..."
                  options={[
                    { value: '', label: 'Todas las plataformas' },
                    ...catalogs.platforms.map(item => ({ value: item.id, label: accessGovernancePolicyCatalogLabel(item) })),
                  ]}
                  onValueChange={technicalPlatformId => updateScope({ technicalPlatformId })}
                />
              </FormLayout.Item>
              <FormLayout.Item label="Aplicación" error={fieldErrors.businessApplicationId}>
                <SingleSelectCombobox
                  title="Aplicación"
                  value={draft.businessApplicationId}
                  disabled={filtersDisabled}
                  isLoading={catalogs.isLoading}
                  error={fieldErrors.businessApplicationId}
                  searchPlaceholder="Buscar aplicación..."
                  options={[
                    { value: '', label: 'Todas las aplicaciones' },
                    ...catalogs.availableApplications.map(item => ({ value: item.id, label: accessGovernancePolicyCatalogLabel(item) })),
                  ]}
                  onValueChange={businessApplicationId => updateScope({ businessApplicationId })}
                />
              </FormLayout.Item>
              <FormLayout.Item label="Tipo de conector" error={fieldErrors.connectorType}>
                <SingleSelectCombobox
                  title="Tipo de conector"
                  value={draft.connectorType}
                  disabled={filtersDisabled}
                  isLoading={catalogs.isLoading}
                  error={fieldErrors.connectorType}
                  searchPlaceholder="Buscar tipo de conector..."
                  options={[
                    { value: '', label: 'Todos los tipos' },
                    ...catalogs.connectorTypes.map(value => ({ value, label: t(value) })),
                  ]}
                  onValueChange={connectorType => updateScope({ connectorType })}
                />
              </FormLayout.Item>
              <FormLayout.Item label="Conector específico" error={fieldErrors.connectorId}>
                <SingleSelectCombobox
                  title="Conector específico"
                  value={draft.connectorId}
                  disabled={filtersDisabled}
                  isLoading={catalogs.isLoading}
                  error={fieldErrors.connectorId}
                  searchPlaceholder="Buscar conector..."
                  options={[
                    { value: '', label: 'Todos los conectores' },
                    ...catalogs.availableConnectors.map(item => ({ value: item.id, label: accessGovernancePolicyCatalogLabel(item) })),
                  ]}
                  onValueChange={connectorId => updateScope({ connectorId })}
                />
              </FormLayout.Item>
              <FormLayout.Item label="Criticidad mínima" htmlFor="access-policy-criticality" error={fieldErrors.minimumCriticality}>
                <CustomSelect
                  id="access-policy-criticality"
                  name="access-policy-criticality"
                  size="full"
                  value={draft.minimumCriticality}
                  disabled={filtersDisabled}
                  options={accessGovernancePolicyCriticalityOptions.map(option => ({ ...option }))}
                  onChange={event => updateScope({ minimumCriticality: event.target.value as AccessGovernancePolicyCriticality })}
                />
              </FormLayout.Item>
            </FormLayout.Section>
          </Tab>

          <Tab name="specific" label="Acceso específico" icon={ShieldCheck}>
            <FormLayout.Section>
              <FormLayout.Item
                label="Acción técnica"
                htmlFor="access-policy-action"
                error={fieldErrors.technicalAction}
                hint={draft.technicalRoleId ? 'No corresponde cuando la política apunta a un Rol técnico.' : undefined}
              >
                <CustomSelect
                  name="access-policy-action"
                  size="full"
                  value={draft.technicalAction}
                  disabled={filtersDisabled || Boolean(draft.technicalRoleId)}
                  options={[
                    { value: '', label: 'Todas las acciones' },
                    ...technicalActions.map(value => ({ value, label: t(value) })),
                  ]}
                  onChange={event => updateScope({ technicalAction: event.target.value })}
                />
              </FormLayout.Item>
              <FormLayout.Grid cols={2}>
                <FormLayout.Item label="Rol técnico" error={fieldErrors.technicalRoleId}
                  hint={draft.technicalAction ? 'Quitá el filtro de Acción técnica para seleccionar un Rol técnico.' : undefined}>
                  <TechnicalRoleSelect
                    {...technicalScope}
                    value={draft.technicalRoleId}
                    matchDeclaredRoleScope
                    emptyLabel="Sin rol técnico"
                    error={fieldErrors.technicalRoleId}
                    disabled={disabled || Boolean(draft.technicalAction)}
                    onChange={(id, item) => setDraft(current => selectAccessGovernanceTarget(current, 'Role', id, catalogs.connectorMap, item))}
                  />
                </FormLayout.Item>
                <FormLayout.Item label="Permiso técnico" error={fieldErrors.technicalPermissionId}>
                  <TechnicalPermissionSelect
                    {...technicalScope}
                    value={draft.technicalPermissionId}
                    technicalAction={draft.technicalAction || null}
                    emptyLabel="Sin permiso técnico"
                    error={fieldErrors.technicalPermissionId}
                    disabled={disabled}
                    onChange={(id, item) => setDraft(current => selectAccessGovernanceTarget(current, 'Permission', id, catalogs.connectorMap, item))}
                  />
                </FormLayout.Item>
              </FormLayout.Grid>
            </FormLayout.Section>
          </Tab>
        </Tabs>
      </SplitLayoutContext.Provider>
    </FormLayout>
  );
}
