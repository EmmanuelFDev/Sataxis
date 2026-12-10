import { useMemo } from 'react';
import { useQuery } from '@tanstack/react-query';
import { CircleHelp } from 'lucide-react';
import { FormLayout } from '@/shared/ui/FormLayout';
import { Input } from '@/components/ui/input';
import { Textarea } from '@/components/ui/textarea';
import { UiTooltip } from '@/components/tooltip/tooltip';
import { MultiSelectCombobox, type MultiSelectOption } from '@/shared/ui/MultiSelectCombobox';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useAuth } from '@/features/auth/AuthContext';
import { certificationProcessApi } from '../../../services/certificationProcessApi';
import type { CertificationFormState } from '../../../domain/certificationDraftMapper';
import type { EntityId } from '@/shared/entityId';

export interface BasicInfoStepProps {
  formState: CertificationFormState;
  formErrors?: Record<string, boolean>;
  disabled?: boolean;
  onFieldChange: <K extends keyof CertificationFormState>(
    field: K,
    value: CertificationFormState[K]
  ) => void;
}

/**
 * Paso 1 del Wizard: Datos Básicos e Identificación de la Campaña.
 * Totalmente desacoplado, recibe estado puro y emite cambios hacia el hook controlador.
 */
export function BasicInfoStep({
  formState,
  formErrors,
  disabled = false,
  onFieldChange,
}: BasicInfoStepProps) {
  const { currentSysUser } = useAuth();
  const ownersQuery = useQuery({
    ...DOMAIN_QUERIES.persons.select,
    queryKey: [...DOMAIN_QUERIES.persons.keys.select, 'certificationOwners', currentSysUser?.id, currentSysUser?.roles],
    queryFn: ({ signal }) => certificationProcessApi.fetchEligibleOwners(signal),
    staleTime: 0,
  });

  const responsibleOptions: MultiSelectOption[] = useMemo(() => {
    return (ownersQuery.data ?? []).map((owner) => ({
      value: String(owner.id),
      label: owner.name,
      description: owner.secondaryText ?? undefined,
    }));
  }, [ownersQuery.data]);

  const selectedOwnerIds = useMemo(() => {
    return formState.owner?.id ? [String(formState.owner.id)] : [];
  }, [formState.owner]);

  const ownerUnavailable = !disabled && ownersQuery.isSuccess && selectedOwnerIds.length > 0
    && !ownersQuery.data.some(owner => String(owner.id) === selectedOwnerIds[0]);

  const handleOwnerChange = (selectedIds: (string | number)[]) => {
    if (selectedIds.length === 0) {
      onFieldChange('owner', null);
      return;
    }

    const selectedId = String(selectedIds[0]);
    const matched = ownersQuery.data?.find((owner) => String(owner.id) === selectedId);
    if (!matched) return;

    onFieldChange('owner', {
      id: selectedId as EntityId,
      code: matched.name,
      name: matched.name,
      description: matched.secondaryText ?? undefined,
    });
  };

  return (
    <FormLayout>
      <FormLayout.Grid cols={2}>
        {/* Columna 1: Identificación y Responsable */}
        <div className="flex flex-col gap-4">
          <FormLayout.Item
            label="Nombre de la Campaña"
            required
            htmlFor="campaign-name"
          >
            <Input
              id="campaign-name"
              type="text"
              disabled={disabled}
              error={Boolean(formErrors?.campaignName)}
              value={formState.campaignName}
              onChange={(e) => onFieldChange('campaignName', e.target.value)}
              placeholder="Ej. Certificación Global Q3 2026"
            />
          </FormLayout.Item>

          <FormLayout.Item
            label={(
              <span className="inline-flex items-center gap-1.5">
                <span>Identidad Responsable (Owner)</span>
                <UiTooltip
                  text="Podés designar una Identidad vigente de tu Empresa con un único Usuario del Sistema activo. Los administradores pueden elegir responsables de otras Empresas."
                  side="top"
                  align="center"
                  triggerClassName="inline-flex w-fit"
                >
                  <span
                    tabIndex={0}
                    role="img"
                    aria-label="Información sobre las identidades responsables disponibles"
                    className="inline-flex cursor-help text-secondary-color"
                  >
                    <CircleHelp className="size-3.5" aria-hidden="true" />
                  </span>
                </UiTooltip>
              </span>
            )}
            required
            htmlFor="campaign-owner"
          >
            <MultiSelectCombobox
              options={responsibleOptions}
              value={selectedOwnerIds}
              selectedOptions={formState.owner ? [{ value: formState.owner.id, label: formState.owner.name }] : []}
              onChange={handleOwnerChange}
              disabled={disabled}
              error={Boolean(formErrors?.owner) || ownerUnavailable}
              placeholder="Seleccionar responsable único..."
              searchPlaceholder="Buscar por nombre, correo o legajo..."
              enableModalPicker={true}
              groupByCategory={false}
              maxSelections={1}
              modalTitle="Seleccionar Identidad Responsable"
              modalDescription="Elige el auditor, oficial de seguridad o líder responsable de esta certificación."
              entityName="Responsables"
              isLoading={ownersQuery.isPending}
            />
            {ownerUnavailable && (
              <p role="alert" className="text-sm text-destructive">
                Tu cuenta no puede designar a esta Identidad. Elegí un responsable de la lista.
              </p>
            )}
            {ownersQuery.isSuccess && responsibleOptions.length === 0 && !disabled && (
              <p role="status" className="text-sm text-secondary-color">
                No hay Identidades responsables disponibles para tu cuenta.
              </p>
            )}
            {ownersQuery.isError && (
              <p role="alert" className="text-secondary-color text-sm">
                No se pudieron cargar las Identidades con un Usuario del Sistema activo.
              </p>
            )}
          </FormLayout.Item>
        </div>

        {/* Columna 2: Descripción y Propósito */}
        <div className="flex flex-col gap-4">
          <FormLayout.Item
            label="Descripción / Propósito"
            htmlFor="campaign-description"
          >
            <Textarea
              id="campaign-description"
              rows={6}
              disabled={disabled}
              error={Boolean(formErrors?.description)}
              value={formState.description}
              onChange={(e) => onFieldChange('description', e.target.value)}
              placeholder="Indique el motivo de la certificación, antecedentes, contexto normativo y alcance general..."
              className="min-h-[160px]"
            />
          </FormLayout.Item>
        </div>
      </FormLayout.Grid>
    </FormLayout>
  );
}
