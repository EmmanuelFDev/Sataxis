import { InlineExclusions, useExclusionDraft } from '../../access-exclusions/ExclusionEditor';
import { useResourcePermission } from '@/features/auth/AuthContext';
import { InstantPicker } from '@/components/ui/InstantPicker';
import { FormItem } from '@/shared/ui/FormLayout';
import { Button } from '@/components/ui/button';
import { Label } from '@/components/ui/label';
import { useOrganizationUnitPositionResolver } from '@/features/organization-unit-positions';
import { OrganizationUnitSelect, type OrganizationUnitOptionItem } from '@/features/organization-units';
import type { PrimaryAssignmentCandidate } from '@/features/persons/domain/personOrganizationalAssignmentValidation';
import { PositionSelect, type PositionOptionItem } from '@/features/positions';
import { notifyError } from '@/shared/hooks/useToastNotification';
import { ActionModalLayout, type ActionModalStepView } from '@/shared/ui/Modal';
import { InlineCallout } from '@/shared/ui/InlineCallout';
import { Switch } from '@/shared/ui/Switch';
import React, { useCallback, useEffect, useId, useMemo, useState } from 'react';
import { usePersonAssignPositionValidation } from '../hooks/usePersonAssignPositionValidation';

import { useUnsavedChangesGuard } from '@/shared/hooks/useUnsavedChangesGuard';

export interface PersonAssignPositionData {
  organizationUnitId: string;
  organizationUnitName?: string;
  organizationUnitCode?: string;
  positionId: string;
  positionName?: string;
  positionCode?: string;
  organizationUnitPositionId: string;
  exclusions?: import('../../access-exclusions/exclusions').Selection;
  isPrimary: boolean;
  validFrom: string;
  validTo: string | null;
}

export interface PersonAssignPositionModalProps {
  open: boolean;
  personId?: string | null;
  onClose: () => void;
  disabled?: boolean;
  isCreate?: boolean;
  isFirstAssignment?: boolean;
  existingAssignments?: PrimaryAssignmentCandidate[];
  isSubmitting?: boolean;
  onSubmit: (data: PersonAssignPositionData) => Promise<boolean | void> | boolean | void;
  className?: string;
  accountReviewControl?: React.ReactNode;
  accountResolutionDirty?: boolean;
  accountStepView?: ActionModalStepView | null;
}

export function PersonAssignPositionModal({
  open,
  personId,
  onClose,
  disabled = false,
  isFirstAssignment = false,
  existingAssignments = [],
  isSubmitting = false,
  onSubmit,
  className,
  accountReviewControl,
  accountResolutionDirty = false,
  accountStepView = null,
}: PersonAssignPositionModalProps) {
  const canManageExclusions = useResourcePermission('Person.ManageAccessExclusions');
  const draft = useExclusionDraft();
  const [selectedUnit, setSelectedUnit] = useState<OrganizationUnitOptionItem | null>(null);
  const [selectedPosition, setSelectedPosition] = useState<PositionOptionItem | null>(null);
  const [isPrimaryDraft, setIsPrimaryDraft] = useState(false);
  const [validFrom, setValidFrom] = useState('');
  const [initialValidFrom, setInitialValidFrom] = useState('');
  const [validTo, setValidTo] = useState('');
  const [hasEnd, setHasEnd] = useState(false);
  const [formError, setFormError] = useState<string | undefined>();
  const [isLocalSubmitting, setIsLocalSubmitting] = useState(false);

  const { resolveOrganizationUnitPosition, isResolving } = useOrganizationUnitPositionResolver();
  const { fieldErrors, validate, clearFieldError, clearErrors, setFieldError } =
    usePersonAssignPositionValidation();

  // Resetear estado al abrir el modal
  useEffect(() => {
    if (open) {
      const initialFrom = new Date().toISOString();
      setValidFrom(initialFrom); setInitialValidFrom(initialFrom);
      setValidTo('');
      draft.reset();
      setHasEnd(false);
      setSelectedUnit(null);
      setSelectedPosition(null);
      setIsPrimaryDraft(isFirstAssignment);
      setFormError(undefined);
      setIsLocalSubmitting(false);
      clearErrors();
    }
  }, [open, isFirstAssignment, clearErrors]);

  // Puestos ya asignados para la unidad organizativa seleccionada
  const assignedPositionIdsForSelectedUnit = useMemo(() => {
    if (!selectedUnit?.id) return [];
    const unitId = String(selectedUnit.id);
    return existingAssignments
      .filter((a) => {
        const itemUnitId = String((a as any).organizationUnitId ?? '');
        const status = (a as any).normalizedStatus;
        const validFromTime = validFrom ? Date.parse(validFrom) : NaN;
        const validToTime = validTo ? Date.parse(validTo) : NaN;
        const overlaps =
          (!a.validTo || !Number.isFinite(validFromTime) || Date.parse(a.validTo) > validFromTime) &&
          (!hasEnd || !Number.isFinite(validToTime) || !a.validFrom || Date.parse(a.validFrom) < validToTime);
        return itemUnitId === unitId && status !== 'Cancelled' && overlaps;
      })
      .map((a) => String((a as any).positionId ?? ''))
      .filter(Boolean);
  }, [selectedUnit?.id, existingAssignments, validFrom, validTo, hasEnd]);

  // El botón NO se bloquea por validación; sólo cuando la operación está en curso o inhabilitada
  const isBusy = disabled || isSubmitting || isLocalSubmitting || isResolving;
  const guard = useUnsavedChangesGuard(open && Boolean(selectedUnit || selectedPosition
    || isPrimaryDraft !== isFirstAssignment || validFrom !== initialValidFrom || validTo || hasEnd || accountResolutionDirty),
    open && (isSubmitting || isLocalSubmitting || isResolving), { registerBeforeClose: false, blockStateChanges: true });
  const close = () => { void guard.discardThen(onClose); };

  const handleSubmit = useCallback(
    async (e?: React.SyntheticEvent | React.MouseEvent | React.KeyboardEvent) => {
      if (e) {
        e.preventDefault();
        e.stopPropagation();
      }
      setFormError(undefined);

      const isPrimaryTarget = isFirstAssignment ? true : isPrimaryDraft;

      // Validación completa a través del hook
      const isValid = validate({
        organizationUnit: selectedUnit,
        position: selectedPosition,
        validFrom,
        hasEnd,
        validTo,
        isPrimary: isPrimaryTarget,
        assignedPositionIdsForSelectedUnit,
        existingAssignments,
      });

      if (!isValid) {
        return;
      }

      if (draft.invalid) { setFormError('Revisá las exclusiones y su motivo antes de continuar.'); return; }
      setIsLocalSubmitting(true);

      try {
        let relationId = selectedPosition?.organizationUnitPositionId;

        if (!relationId && selectedUnit && selectedPosition) {
          try {
            const result = await resolveOrganizationUnitPosition({
              organizationUnitId: String(selectedUnit.id),
              positionId: String(selectedPosition.id),
            });
            relationId = result.organizationUnitPositionId ?? '';
          } catch {
            const techMessage = 'No se pudo validar la posición seleccionada. Intentá nuevamente.';
            setFieldError('position', techMessage);
            notifyError(techMessage);
            return;
          }
        }

        if (!relationId) {
          const message = 'La posición seleccionada no está habilitada para esta unidad organizativa.';
          setFieldError('position', message);
          notifyError(message);
          return;
        }

        const result = await onSubmit({
          organizationUnitId: String(selectedUnit!.id),
          organizationUnitName: selectedUnit!.name || undefined,
          organizationUnitCode: selectedUnit!.code || undefined,
          positionId: String(selectedPosition!.id),
          positionName: selectedPosition!.name || undefined,
          positionCode: selectedPosition!.code || undefined,
          organizationUnitPositionId: relationId,
          exclusions: draft.selection,
          isPrimary: isPrimaryTarget,
          validFrom,
          validTo: hasEnd ? validTo : null,
        });

        if (result !== false) {
          onClose();
        }
      } catch (err: any) {
        const errorMsg = err?.message || 'Ocurrió un error al asignar el puesto.';
        setFormError(errorMsg);
        notifyError(errorMsg);
      } finally {
        setIsLocalSubmitting(false);
      }
    },
    [
      draft.invalid, draft.selection,
      isFirstAssignment,
      isPrimaryDraft,
      validate,
      selectedUnit,
      selectedPosition,
      validFrom,
      hasEnd,
      validTo,
      assignedPositionIdsForSelectedUnit,
      existingAssignments,
      resolveOrganizationUnitPosition,
      setFieldError,
      onSubmit,
      onClose,
    ]
  );

  return (
    <ActionModalLayout
      open={open}
      onClose={close}
      title="Asignar puesto"
      subtitle="Estructura formal de la Identidad en la organización."
      modalHeight="auto"
      activeStepView={accountStepView}
      disabled={disabled}
      isSubmitting={isSubmitting || isLocalSubmitting}
      className={className}
      onKeyDown={(e) => {
        if (e.key === 'Enter' && !isBusy) {
          e.preventDefault();
          e.stopPropagation();
          void handleSubmit(e);
        }
      }}
      footer={
        <>
          {accountReviewControl}
          <Button
            type="button"
            variant="ghost"
            size="sm"
            onClick={(e) => {
              e.preventDefault();
              e.stopPropagation();
              close();
            }}
            disabled={isSubmitting || isLocalSubmitting}
            className="h-9 px-4"
          >
            Cancelar
          </Button>
          <Button
            type="button"
            variant="primary"
            size="sm"
            onClick={(e) => {
              e.preventDefault();
              e.stopPropagation();
              void handleSubmit(e);
            }}
            disabled={isBusy}
            className="h-9 px-4"
            data-testid="submit-assign-position-btn"
          >
            {isBusy ? 'Asignar' : 'Asignar'}
          </Button>
        </>
      }
    >
      {formError && (
        <InlineCallout tone="danger" size="sm">
          {formError}
        </InlineCallout>
      )}

      {/* Unidad Organizativa */}
      <div className="flex flex-col gap-1.5">
        <Label required>
          Unidad organizativa
        </Label>
        <OrganizationUnitSelect
          value={selectedUnit?.id ?? ''}
          selectedOption={selectedUnit}
          onChange={(_unitId, option) => { void draft.replace(() => {
            clearFieldError('organizationUnit');
            setSelectedUnit(option ?? null);
            clearFieldError('position');
            setSelectedPosition(null);
          }); }}
          disabled={isBusy}
          error={fieldErrors.organizationUnit}
          placeholder="Seleccionar unidad organizativa..."
        />
        {fieldErrors.organizationUnit && (
          <p className="text-xs text-destructive" role="alert">
            {fieldErrors.organizationUnit}
          </p>
        )}
      </div>

      {/* Puesto */}
      <div className="flex flex-col gap-1.5">
        <Label required>
          Puesto
        </Label>
        <PositionSelect
          value={selectedPosition?.id ?? ''}
          selectedOption={selectedPosition}
          organizationUnitId={selectedUnit?.id}
          excludeIds={assignedPositionIdsForSelectedUnit}
          error={fieldErrors.position}
          onChange={(_posId, option) => { void draft.replace(() => {
            clearFieldError('position');
            setSelectedPosition(option ?? null);
          }); }}
          disabled={isBusy || !selectedUnit}
          placeholder={
            !selectedUnit
              ? 'Primero seleccione una unidad...'
              : 'Seleccionar puesto de la unidad...'
          }
        />
        {fieldErrors.position && (
          <p className="text-xs text-destructive" role="alert">
            {fieldErrors.position}
          </p>
        )}
      </div>

      {/* Fecha y hora de inicio */}
      <div className="flex flex-col gap-1.5">
        <FormItem required>
          <InstantPicker
            value={validFrom}
            onChange={(val) => {
              clearFieldError('validFrom');
              if (fieldErrors.validTo) clearFieldError('validTo');
              setValidFrom(val);
            }}
            required
            disabled={isBusy}
            error={fieldErrors.validFrom}
          />
        </FormItem>
        {fieldErrors.validFrom && (
          <p className="text-xs text-destructive" role="alert">
            {fieldErrors.validFrom}
          </p>
        )}
      </div>

      {/* Definir finalización */}
      <SwitchLabel
        label="Definir finalización"
        checked={hasEnd}
        onCheckedChange={(checked) => {
          setHasEnd(checked);
          if (!checked) clearFieldError('validTo');
        }}
        disabled={isBusy}
      />

      {/* Fecha y hora de fin */}
      {hasEnd && (
        <div className="flex flex-col gap-1.5">
          <FormItem label="" required>
            <InstantPicker
              value={validTo}
              onChange={(val) => {
                clearFieldError('validTo');
                setValidTo(val);
              }}
              required
              disabled={isBusy}
              error={fieldErrors.validTo}
            />
          </FormItem>
          {fieldErrors.validTo && (
            <p className="text-xs text-destructive" role="alert">
              {fieldErrors.validTo}
            </p>
          )}
        </div>
      )}

      {canManageExclusions && open && selectedPosition?.organizationUnitPositionId && validFrom && <InlineExclusions draft={draft} disabled={isBusy}
        context={{ personId, origin: 'Position', organizationUnitPositionId: String(selectedPosition.organizationUnitPositionId),
          validFrom, validTo: hasEnd && validTo ? validTo : undefined }} />}
      {/* Switch de Asignación Principal */}
      <div className="pt-2 border-t border-soft">
        <SwitchLabel
          label="Marcar como asignación principal"
          subtitle={
            isFirstAssignment
              ? 'La primera asignación debe ser la principal'
              : 'Define si esta asignación es la principal para la identidad'
          }
          checked={isFirstAssignment ? true : isPrimaryDraft}
          onCheckedChange={(checked) => {
            clearFieldError('primary');
            if (!isFirstAssignment) {
              setIsPrimaryDraft(checked);
            }
          }}
          disabled={disabled || isFirstAssignment || isSubmitting || isLocalSubmitting}
        />
        {fieldErrors.primary && (
          <p className="mt-1.5 text-xs text-destructive" role="alert">
            {fieldErrors.primary}
          </p>
        )}
      </div>
    </ActionModalLayout>
  );
}

export interface SwitchLabelProps {
  id?: string;
  label: string;
  subtitle?: string;
  disabled?: boolean;
  checked: boolean;
  onCheckedChange: (checked: boolean) => void;
}

export function SwitchLabel({
  id: customId,
  label,
  subtitle,
  disabled = false,
  checked,
  onCheckedChange,
}: SwitchLabelProps) {
  const generatedId = useId();
  const id = customId || generatedId;

  return (
    <div className="flex items-center justify-between gap-4 w-full">
      <div className="flex flex-col gap-1 select-none">
        <Label htmlFor={id} className="flex items-center gap-2 text-sm leading-none font-medium select-none group-data-[disabled=true]:pointer-events-none group-data-[disabled=true]:opacity-50 peer-disabled:cursor-default peer-disabled:opacity-50">
          {label}
        </Label>
        {subtitle && (
          <small className="text-xs text-secondary-color">{subtitle}</small>
        )}
      </div>
      <Switch id={id} checked={checked} onCheckedChange={onCheckedChange} disabled={disabled} />
    </div>
  );
}

export default PersonAssignPositionModal;
