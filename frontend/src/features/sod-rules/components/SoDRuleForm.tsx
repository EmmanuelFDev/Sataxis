import type { Dispatch, SetStateAction } from 'react';
import { Input } from '@/components/ui/input';
import { DatePicker } from '@/components/ui/DatePicker';
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select';
import { Textarea } from '@/components/ui/textarea';
import { BusinessApplicationSelect } from '@/features/business-applications/components/BusinessApplicationSelect';
import { sataxisConfirm } from '@/features/dialogs/SataxisDialogs';
import { TechnicalPermissionSelect } from '@/features/catalog/TechnicalPermissionSelect';
import { TechnicalRoleSelect } from '@/features/catalog/TechnicalRoleSelect';
import type { TechnicalAccessItem } from '@/features/catalog/technicalAccessTypes';
import { TechnicalPlatformSelect } from '@/features/technical-platforms/components/TechnicalPlatformSelect';
import { FormGrid, FormItem } from '@/shared/ui/FormLayout';
import { Switch } from '@/shared/ui/Switch';
import { Tab, Tabs } from '@/shared/ui/Tabs/Tabs';
import { OperationalAlerts } from '@/shared/ui/OperationalAlerts';
import { FullscreenFormHeader } from '@/shared/ui/FullscreenFormHeader';
import { ShieldAlert } from 'lucide-react';
import type { SoDRule } from '../api/sodRuleContracts';
import type { SoDRuleDraft } from '../domain/sodRuleModel';
import type { SoDRuleFormErrors } from '../hooks/useSoDRuleValidation';

function parseDate(value: string): Date | undefined {
  if (!value) return undefined;
  const [year, month, day] = value.split('-').map(Number);
  return year && month && day ? new Date(year, month - 1, day) : undefined;
}

function formatDate(value: Date | undefined): string {
  if (!value) return '';
  const year = value.getFullYear();
  const month = String(value.getMonth() + 1).padStart(2, '0');
  const day = String(value.getDate()).padStart(2, '0');
  return `${year}-${month}-${day}`;
}

interface SoDRuleFormProps {
  draft: SoDRuleDraft;
  setDraft: Dispatch<SetStateAction<SoDRuleDraft>>;
  disabled: boolean;
  disabledStatus?: boolean;
  allowActive?: boolean;
  errors?: SoDRuleFormErrors;
  rule?: SoDRule | null;
}

export function SoDRuleForm({ draft, setDraft, disabled, disabledStatus = false, allowActive = true, errors = {}, rule }: SoDRuleFormProps) {
  const update = <K extends keyof SoDRuleDraft>(key: K, value: SoDRuleDraft[K]) => {
    setDraft(current => ({ ...current, [key]: value }));
  };
  const selectSide = (side: 'first' | 'second', kind: 'role' | 'permission', id: string, item?: TechnicalAccessItem) => {
    if (side === 'first') {
      setDraft(current => ({
        ...current,
        firstTechnicalRoleId: kind === 'role' ? id : '',
        firstTechnicalPermissionId: kind === 'permission' ? id : '',
        firstTechnicalAccessPlatformId: item?.technicalPlatformId ?? undefined,
      }));
      return;
    }
    setDraft(current => ({
      ...current,
      secondTechnicalRoleId: kind === 'role' ? id : '',
      secondTechnicalPermissionId: kind === 'permission' ? id : '',
      secondTechnicalAccessPlatformId: item?.technicalPlatformId ?? undefined,
    }));
  };
  const resolveSide = (side: 'first' | 'second', item: TechnicalAccessItem) => {
    setDraft(current => {
      const selectedId = side === 'first'
        ? current.firstTechnicalRoleId || current.firstTechnicalPermissionId
        : current.secondTechnicalRoleId || current.secondTechnicalPermissionId;
      const platformField = side === 'first' ? 'firstTechnicalAccessPlatformId' : 'secondTechnicalAccessPlatformId';
      if (selectedId !== item.id || current[platformField] === item.technicalPlatformId) return current;
      return { ...current, [platformField]: item.technicalPlatformId ?? undefined };
    });
  };
  const changePlatform = async (technicalPlatformId: string) => {
    if (technicalPlatformId === draft.technicalPlatformId) return;
    const hasSelectedAccess = Boolean(
      draft.firstTechnicalRoleId || draft.firstTechnicalPermissionId ||
      draft.secondTechnicalRoleId || draft.secondTechnicalPermissionId,
    );
    if (hasSelectedAccess) {
      const confirmed = await sataxisConfirm(
        'Cambiar la Plataforma Técnica limpiará los dos accesos incompatibles seleccionados para evitar una regla fuera de alcance.',
        { title: 'Cambiar Plataforma Técnica', confirmLabel: 'Cambiar', tone: 'primary' },
      );
      if (!confirmed) return;
    }
    setDraft(current => ({
      ...current,
      technicalPlatformId,
      firstTechnicalRoleId: '',
      firstTechnicalPermissionId: '',
      secondTechnicalRoleId: '',
      secondTechnicalPermissionId: '',
      firstTechnicalAccessPlatformId: undefined,
      secondTechnicalAccessPlatformId: undefined,
    }));
  };

  return (
    <div className="flex min-h-0 flex-1 flex-col">
      <FullscreenFormHeader
        title={draft.name || 'Regla SoD'}
        description="Incompatibilidades y segregación de funciones."
        icon={<ShieldAlert size={20} />}
      />
      <Tabs<'general' | 'incompatibilities' | 'configuration'>
      defaultValue="general"
      ariaLabel="Secciones de la regla SoD"
      validationErrors={{ ...errors }}
      errorFieldsByTab={{
        general: ['code', 'name', 'severity', 'status'],
        incompatibilities: ['firstSide', 'secondSide', 'sides'],
        configuration: ['definitionSource', 'validity'],
      }}
      scrollMask={{ fadeEdges: 'end', dynamic: true }}
      contentClassName="overflow-y-auto"
    >
      <Tab name="general" label="General">
        <div className="space-y-5">
          <FormGrid cols={2}>
            <FormItem label="Código" required error={errors.code}>
              <Input value={draft.code} onChange={event => update('code', event.target.value)} disabled={disabled} />
            </FormItem>
            <FormItem label="Nombre" required error={errors.name}>
              <Input value={draft.name} onChange={event => update('name', event.target.value)} disabled={disabled} />
            </FormItem>
            <FormItem label="Plataforma Técnica">
              <TechnicalPlatformSelect
                value={draft.technicalPlatformId}
                selectedOption={rule?.technicalPlatformName ? {
                  id: draft.technicalPlatformId,
                  name: rule.technicalPlatformName,
                  code: rule.technicalPlatformCode ?? undefined,
                } : null}
                onChange={id => { void changePlatform(id); }}
                disabled={disabled}
                emptyLabel="Sin Plataforma Técnica específica"
              />
            </FormItem>
            <FormItem label="Aplicación">
              <BusinessApplicationSelect
                value={draft.businessApplicationId}
                onChange={id => update('businessApplicationId', id)}
                disabled={disabled}
              />
            </FormItem>
          </FormGrid>


          <FormGrid cols={2}>
            <FormItem label="Criticidad" required error={errors.severity}>
              <Select value={draft.severity} onValueChange={value => { if (value) update('severity', value); }} disabled={disabled}>
                <SelectTrigger aria-label="Criticidad"><SelectValue /></SelectTrigger>
                <SelectContent>
                  <SelectItem value="Low">Baja</SelectItem>
                  <SelectItem value="Medium">Media</SelectItem>
                  <SelectItem value="High">Alta</SelectItem>
                  <SelectItem value="Critical">Crítica</SelectItem>
                </SelectContent>
              </Select>
            </FormItem>
            <FormItem label="Estado" required error={errors.status}>
              <Select value={draft.status} onValueChange={value => { if (value) update('status', value); }} disabled={disabled || disabledStatus}>
                <SelectTrigger aria-label="Estado"><SelectValue /></SelectTrigger>
                <SelectContent>
                  <SelectItem value="Active" disabled={!allowActive}>Activo</SelectItem>
                  <SelectItem value="Inactive">Inactivo</SelectItem>
                </SelectContent>
              </Select>
            </FormItem>
          </FormGrid>
          <FormGrid cols={1}>
            <FormItem label="Descripción">
              <Textarea value={draft.description} onChange={event => update('description', event.target.value)} rows={3} disabled={disabled} />
            </FormItem>
          </FormGrid>

          <OperationalAlerts
            governedOperations={rule?.governedOperations ?? []}
            pendingOperations={rule?.pendingOperations}
          />
        </div>
      </Tab>


      <Tab name="incompatibilities" label="Incompatibilidades">
        <div className="space-y-4">

          <FormGrid cols={2}>
            <FormItem label="Primer acceso incompatible" required error={errors.firstSide}>
              <div className="space-y-4 border border-soft rounded-lg p-4">
                <FormItem label="Rol Técnico del primer acceso">
                  <TechnicalRoleSelect
                    value={draft.firstTechnicalRoleId}
                    businessApplicationId={draft.businessApplicationId || null}
                    onChange={(id, item) => selectSide('first', 'role', id, item)}
                    onResolvedItem={item => resolveSide('first', item)}
                    disabled={disabled}
                  />
                </FormItem>
                <FormItem label="Permiso Técnico del primer acceso">
                  <TechnicalPermissionSelect
                    value={draft.firstTechnicalPermissionId}
                    businessApplicationId={draft.businessApplicationId || null}
                    onChange={(id, item) => selectSide('first', 'permission', id, item)}
                    onResolvedItem={item => resolveSide('first', item)}
                    disabled={disabled}
                  />
                </FormItem>
              </div>
            </FormItem>
            <FormItem label="Segundo acceso incompatible" required error={errors.secondSide || errors.sides}>
              <div className="space-y-4 border border-soft rounded-lg p-4">
                <FormItem label="Rol Técnico del segundo acceso">
                  <TechnicalRoleSelect
                    value={draft.secondTechnicalRoleId}
                    businessApplicationId={draft.businessApplicationId || null}
                    onChange={(id, item) => selectSide('second', 'role', id, item)}
                    onResolvedItem={item => resolveSide('second', item)}
                    disabled={disabled}
                  />
                </FormItem>
                <FormItem label="Permiso Técnico del segundo acceso">
                  <TechnicalPermissionSelect
                    value={draft.secondTechnicalPermissionId}
                    businessApplicationId={draft.businessApplicationId || null}
                    onChange={(id, item) => selectSide('second', 'permission', id, item)}
                    onResolvedItem={item => resolveSide('second', item)}
                    disabled={disabled}
                  />
                </FormItem>
              </div>
            </FormItem>
          </FormGrid>
          <p className="text-sm text-secondary-color">
            Definí los dos accesos que no pueden coexistir. Para cada uno, elegí un Rol Técnico o un Permiso Técnico.
          </p>
        </div>
      </Tab>

      <Tab name="configuration" label="Configuración">
        <div className="space-y-5">
          <FormGrid cols={1}>
            <FormItem label="Origen de definición" required error={errors.definitionSource}>
              <Select value={draft.definitionSource} onValueChange={value => { if (value) update('definitionSource', value); }} disabled={disabled}>
                <SelectTrigger aria-label="Origen de definición"><SelectValue /></SelectTrigger>
                <SelectContent>
                  <SelectItem value="Manual">Manual</SelectItem>
                  <SelectItem value="Matrix">Matriz</SelectItem>
                  <SelectItem value="Imported">Importada</SelectItem>
                </SelectContent>
              </Select>
            </FormItem>
          </FormGrid>
          <FormGrid cols={3}>
            <FormItem label="Tipo de vigencia" error={errors.validity}>
              <Select
                value={draft.validityMode}
                onValueChange={value => {
                  // El select nativo de Radix puede emitir vacío al montarse en
                  // el formulario. Vacío no es una modalidad de vigencia.
                  if (value === 'Permanente' || value === 'Temporal') update('validityMode', value);
                }}
                disabled={disabled}
              >
                <SelectTrigger aria-label="Tipo de vigencia"><SelectValue /></SelectTrigger>
                <SelectContent>
                  <SelectItem value="Permanente">Permanente</SelectItem>
                  <SelectItem value="Temporal">Temporal</SelectItem>
                </SelectContent>
              </Select>
            </FormItem>
            {draft.validityMode === 'Temporal' && <>
              <FormItem label="Vigente desde">
                <DatePicker
                  value={parseDate(draft.validFrom)}
                  onChange={value => update('validFrom', formatDate(value))}
                  placeholder="Sin fecha de inicio"
                  formatPattern="dd/MM/yyyy"
                  disabled={disabled}
                />
              </FormItem>
              <FormItem label="Vigente hasta">
                <DatePicker
                  value={parseDate(draft.validTo)}
                  onChange={value => update('validTo', formatDate(value))}
                  placeholder="Sin fecha de fin"
                  formatPattern="dd/MM/yyyy"
                  disabled={disabled}
                />
              </FormItem>
            </>}
          </FormGrid>
          <FormItem label="Gobierno">
            <Switch
              label="Requiere excepción aprobada"
              checked={draft.requiresAccessException}
              onCheckedChange={checked => update('requiresAccessException', checked)}
              disabled={disabled}
            />
          </FormItem>
        </div>
      </Tab>
      </Tabs>
    </div>
  );
}
