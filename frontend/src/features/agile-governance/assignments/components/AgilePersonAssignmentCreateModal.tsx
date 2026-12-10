import { InlineExclusions, useExclusionDraft } from '@/features/persons/access-exclusions/ExclusionEditor';
import { useResourcePermission } from '@/features/auth/AuthContext';
import { useFormalLogicalAccountReview } from '@/features/persons/organization/hooks/useFormalLogicalAccountReview';
import { LogicalAccountReviewButton, useFormalLogicalAccountStepView } from '@/features/persons/organization/components/FormalLogicalAccountReview';
import { previewAgileAssignmentAccounts } from '@/features/persons/agile/api/personAgileAssignmentsRepository';
import { useEffect, useState } from 'react';
import { Button } from '@/components/ui/button';
import { InlineCallout } from '@/shared/ui/InlineCallout';
import { InstantPicker } from '@/components/ui/InstantPicker';
import { isExactInstant } from '@/services/exactSystemTime';
import { useSystemTimeZone } from '@/services/systemTimeZone';
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from '@/components/ui/select';
import type {
  AgileValidityPeriod,
  CreatePersonAgileRoleAssignmentPayload,
} from '@/features/persons/agile/domain/personAgileAssignment.types';
import { validateAgilePersonAssignmentAvailability } from '../api/agilePersonAssignmentsRepository';
import { AgileAssignmentValidityWarning } from '@/features/persons/agile/components/AgileAssignmentValidityWarning';
import { usePersonFunctionPolicy } from '@/shared/hooks/usePersonFunctionPolicy';
import { useActionExecutionPolicy } from '@/features/access-approval-policy/hooks/useActionExecutionPolicy';
import { combineOperationReasonPolicies, confirmOperationReason } from '@/shared/governed-operations/confirmOperationReason';
import { useUnsavedChangesGuard } from '@/shared/hooks/useUnsavedChangesGuard';
import type { EntityId } from '@/shared/entityId';
import { FormItem } from '@/shared/ui/FormLayout';
import { ActionModalLayout } from '@/shared/ui/Modal';
import type { AgileRoleConfigurationStructureReference } from '../../role-configurations/domain/agileRoleConfiguration.types';
import { AgilePersonPicker } from '../../shared/components/AgilePersonPicker';
import { AgileRolePicker } from '../../shared/components/AgileRolePicker';
import type { AgileEntityReference } from '../../shared/domain/agileCommon.types';
import { AgileRoleStructurePicker } from './AgileRoleStructurePicker';
import { agileAssignmentEffectiveDetails } from '../domain/agileAssignmentPresentation';

export type AgilePersonAssignmentTarget =
  | {
    scope: 'structure';
    structure: AgileRoleConfigurationStructureReference;
  }
  | {
    scope: 'role';
    role: AgileEntityReference;
  };

export interface AgilePersonAssignmentModalItem {
  id: EntityId;
  personId: EntityId;
  personName: string;
  employeeNumber?: string | null;
  assignmentMode?: string | null;
  structureType: AgileRoleConfigurationStructureReference['structureType'];
  structureId: EntityId;
  structureName: string;
  agileRoleId: EntityId;
  agileRoleCode?: string | null;
  agileRoleName: string;
  validFrom?: string | null;
  validTo?: string | null;
  effectiveValidity?: AgileValidityPeriod | null;
}

const ASSIGNMENT_MODES = [
  { value: 'Permanente', label: 'Permanente' },
  { value: 'Temporal', label: 'Temporal' },
  { value: 'Suplencia', label: 'Suplencia' },
  { value: 'Excepción', label: 'Excepción' },
] as const;

export function AgilePersonAssignmentCreateModal({
  open,
  target,
  mode = 'create',
  assignment,
  isSubmitting,
  onClose,
  onSubmit,
}: {
  open: boolean;
  target: AgilePersonAssignmentTarget;
  mode?: 'create' | 'view';
  assignment?: AgilePersonAssignmentModalItem | null;
  isSubmitting: boolean;
  onClose: () => void;
  onSubmit?: (payload: CreatePersonAgileRoleAssignmentPayload) => Promise<boolean | void>;
}) {
  const isViewing = mode === 'view';
  const { data: timeZone } = useSystemTimeZone(open && isViewing);
  const effectiveDetails = isViewing && assignment ? agileAssignmentEffectiveDetails(assignment, timeZone?.ianaId) : undefined;
  const policy = usePersonFunctionPolicy(open && !isViewing);
  const allowMultiple = policy.data?.allowMultipleSimultaneousPersonFunctions === true;
  const draft = useExclusionDraft();
  const [person, setPerson] = useState<AgileEntityReference | null>(null);
  const [selectedStructure, setSelectedStructure] =
    useState<AgileRoleConfigurationStructureReference | null>(null);
  const [selectedRole, setSelectedRole] = useState<AgileEntityReference | null>(null);
  const [assignmentMode, setAssignmentMode] = useState('Permanente');
  const [validFromDate, setValidFromDate] = useState('');
  const [initialValidFrom, setInitialValidFrom] = useState('');
  const [validToDate, setValidToDate] = useState('');
  const [reason, setReason] = useState('');
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    if (!open) return;
    draft.reset();
    setPerson(assignment ? {
      id: assignment.personId,
      code: assignment.employeeNumber ?? '',
      name: assignment.personName,
    } : null);
    setSelectedStructure(assignment && target.scope === 'role' ? {
      id: assignment.structureId,
      code: '',
      name: assignment.structureName,
      structureType: assignment.structureType,
    } : null);
    setSelectedRole(assignment && target.scope === 'structure' ? {
      id: assignment.agileRoleId,
      code: assignment.agileRoleCode ?? '',
      name: assignment.agileRoleName,
    } : null);
    setAssignmentMode(assignment?.assignmentMode?.trim() || 'Permanente');
    const initialFrom = assignment ? assignment.validFrom ?? '' : new Date().toISOString();
    setValidFromDate(initialFrom); setInitialValidFrom(initialFrom);
    setValidToDate(assignment?.validTo ?? '');
    setReason('');
    setError(null);
  }, [assignment, open, target.scope, target.scope === 'structure' ? target.structure.id : target.role.id]);

  const structure = target.scope === 'structure' ? target.structure : selectedStructure;
  const canAssign = useResourcePermission(`Person.AssignAgileRoleIn${structure?.structureType ?? 'Tribe'}`);
  const canManageExclusions = useResourcePermission('Person.ManageAccessExclusions');
  const role = target.scope === 'role' ? target.role : selectedRole;
  const assignmentPolicy = useActionExecutionPolicy({
    entityType: 'Person',
    operationType: `AssignAgileRoleIn${structure?.structureType ?? 'Tribe'}`,
  });
  const accountReview = useFormalLogicalAccountReview();
  const accountStepView = useFormalLogicalAccountStepView({
    rows: accountReview.rows,
    previous: accountReview.previous,
    complete: accountReview.complete,
    step1Label: 'Asignación',
  });
  const [isConfirming, setIsConfirming] = useState(false);
  const isBusy = isSubmitting || isConfirming;
  const guard = useUnsavedChangesGuard(!isViewing && open && Boolean(person || selectedStructure || selectedRole
    || assignmentMode !== 'Permanente' || validFromDate !== initialValidFrom || validToDate || reason || accountReview.hasChanges),
    open && isBusy, { registerBeforeClose: false, blockStateChanges: true });
  const close = () => { void guard.discardThen(onClose); };

  const handleConfirm = async () => {
    if (isViewing || !onSubmit || isBusy) return;
    if (draft.invalid) { setError('Revisá las exclusiones y su motivo antes de continuar.'); return; }
    setError(null);
    if (!policy.data || policy.isError) {
      setError('No se pudo consultar la política de funciones. Intentá nuevamente.');
      return;
    }
    if (!person) {
      setError('Debes seleccionar una identidad.');
      return;
    }
    if (!structure) {
      setError('Debes seleccionar una estructura donde el Rol Agile esté configurado.');
      return;
    }
    if (!canAssign) {
      setError('No tenés permiso para asignar identidades en este tipo de estructura.');
      return;
    }
    if (!role) {
      setError('Debes seleccionar un Rol Agile habilitado para la estructura.');
      return;
    }
    const validFrom = validFromDate;
    const validTo = assignmentMode === 'Permanente' ? '' : validToDate;
    if (!isExactInstant(validFromDate) || (assignmentMode !== 'Permanente' && !isExactInstant(validToDate))) {
      setError('Debes ingresar las fechas desde y hasta para una modalidad no permanente.');
      return;
    }
    if (validFrom && validTo && Date.parse(validTo) <= Date.parse(validFrom)) {
      setError('La fecha hasta no puede ser anterior a la fecha desde.');
      return;
    }

    if (!isExactInstant(validFromDate) || (assignmentMode !== 'Permanente' && !isExactInstant(validToDate))) {
      setError('Seleccione fecha y hora exactas válidas para la asignación.');
      return;
    }
    const reasonPolicy = combineOperationReasonPolicies([assignmentPolicy]);
    if (!reasonPolicy) {
      setError('No se pudo consultar la política de Motivo. Intentá nuevamente.');
      return;
    }
    const payload = {
      exclusions: draft.selection,
      personId: person.id,
      structureType: structure.structureType,
      structureId: structure.id,
      agileRoleId: role.id,
      assignmentMode,
      validFrom,
      validTo: assignmentMode === 'Permanente' ? null : validTo,
    };
    setIsConfirming(true);
    try {
      await validateAgilePersonAssignmentAvailability(payload);
      const decisions = await accountReview.review(await previewAgileAssignmentAccounts(payload));
      if (decisions === null) return;
      const confirmedReason = await confirmOperationReason('create', reasonPolicy, reason, setReason, {
        title: 'Asignar estructura Ágil',
        message: [`¿Asignar ${role.name} a ${person.name} en ${structure.name}?`, accountReview.describe(decisions)].filter(Boolean).join('\n\n'),
        confirmLabel: 'Asignar',
      });
      if (confirmedReason === null) return;
      const result = await onSubmit({ ...payload, reason: confirmedReason, logicalAccountDecisions: decisions });
      if (result !== false) onClose();
    } catch (submitError) {
      setError(submitError instanceof Error ? submitError.message : 'No se pudo crear la asignación gobernada.');
    } finally {
      setIsConfirming(false);
    }
  };

  const incomplete = !person || !structure || !role
    || !isExactInstant(validFromDate) || (assignmentMode !== 'Permanente' && !isExactInstant(validToDate));
  const subtitle = target.scope === 'structure'
    ? isViewing
      ? `Consulta la asignación de ${assignment?.personName ?? 'la identidad'} en ${target.structure.name}.`
      : `Asigna una identidad a ${target.structure.name} mediante un Rol Agile habilitado.`
    : isViewing
      ? `Consulta la asignación de ${target.role.name} a ${assignment?.personName ?? 'la identidad'}.`
      : `Asigna ${target.role.name} a una identidad dentro de una estructura configurada.`;
  const fieldsDisabled = isViewing || isBusy;

  return (
    <ActionModalLayout
      open={open}
      onClose={close}
      title="Asignar identidad"
      subtitle={subtitle}
      maxWidth="w-full max-w-xl"
      modalHeight="auto"
      activeStepView={accountStepView}
      isSubmitting={isBusy}
      footer={(
        isViewing ? (
          <Button type="button" variant="ghost" size="sm" onClick={onClose}>
            Cerrar
          </Button>
        ) : <>
          <LogicalAccountReviewButton visible={accountReview.hasReviewedAccounts} disabled={isBusy} onReview={accountReview.reconsider} />
          <Button type="button" variant="ghost" size="sm" onClick={close} disabled={isBusy}>
            Cancelar
          </Button>
          <Button
            type="button"
            variant="default"
            size="sm"
            disabled={incomplete || isBusy}
            onClick={() => { void handleConfirm(); }}
          >
            Asignar
          </Button>
        </>
      )}
    >
      <div className="space-y-4 py-1">
        {error && (
          <InlineCallout tone="danger" size="sm">
            {error}
          </InlineCallout>
        )}

        <FormItem label="Identidad" required>
          <AgilePersonPicker
            value={person}
            onChange={next => { void draft.replace(() => setPerson(next)); }}
            disabled={fieldsDisabled}
            placeholder="Seleccionar identidad"
          />
        </FormItem>

        {target.scope === 'role' && (
          <FormItem label="Estructura Agile" required>
            <AgileRoleStructurePicker
              agileRoleId={target.role.id}
              value={selectedStructure}
              onChange={next => { void draft.replace(() => setSelectedStructure(next)); }}
              disabled={fieldsDisabled}
            />
          </FormItem>
        )}

        {target.scope === 'structure' && (
          <FormItem label="Rol Agile" required>
            <AgileRolePicker
              structureType={target.structure.structureType}
              structureId={target.structure.id}
              value={selectedRole}
              onChange={next => { void draft.replace(() => setSelectedRole(next)); }}
              disabled={fieldsDisabled}
              placeholder="Seleccionar Rol Agile habilitado"
            />
          </FormItem>
        )}

        <FormItem label="Modalidad" required>
          <Select value={assignmentMode} onValueChange={setAssignmentMode} disabled={fieldsDisabled}>
            <SelectTrigger className="h-9 w-full text-xs">
              <SelectValue placeholder="Seleccionar modalidad" />
            </SelectTrigger>
            <SelectContent>
              {ASSIGNMENT_MODES.map(mode => (
                <SelectItem key={mode.value} value={mode.value}>{mode.label}</SelectItem>
              ))}
            </SelectContent>
          </Select>
        </FormItem>

        <FormItem label="Fecha y hora desde" required>
          <InstantPicker value={validFromDate} onChange={setValidFromDate} required disabled={fieldsDisabled} />
        </FormItem>
        {assignmentMode !== 'Permanente' && <FormItem label="Fecha y hora hasta (fin exclusivo)" required>
          <InstantPicker value={validToDate} onChange={setValidToDate} required disabled={fieldsDisabled} />
        </FormItem>}

        {open && !isViewing && structure && role && (assignmentMode === 'Permanente' || validToDate) && (
          <AgileAssignmentValidityWarning structureType={structure.structureType} structureId={structure.id} agileRoleId={role.id}
            validFrom={validFromDate} validTo={assignmentMode === 'Permanente' ? '' : validToDate} />
        )}
        {!isViewing && canManageExclusions && person && structure && role && validFromDate && <InlineExclusions draft={draft} disabled={isBusy}
          context={{ personId: person.id, origin: structure.structureType, structureId: structure.id, agileRoleId: role.id,
            validFrom: validFromDate, validTo: assignmentMode !== 'Permanente' && validToDate ? validToDate : undefined }} />}
        {effectiveDetails && <p className="text-sm text-secondary-color">{effectiveDetails}</p>}

        {!isViewing && <p className="rounded-lg border border-soft bg-muted/30 p-2.5 text-xs leading-relaxed text-secondary-color">
          {allowMultiple
            ? 'La Identidad puede cumplir distintos roles en la estructura según la política global.'
            : 'La política global permite como máximo un rol activo por Identidad en cada estructura Agile.'}
        </p>}
      </div>
    </ActionModalLayout>
  );
}
