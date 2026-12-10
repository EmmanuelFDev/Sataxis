import { InlineExclusions, useExclusionDraft } from '../../access-exclusions/ExclusionEditor';
import { useResourcePermission } from '@/features/auth/AuthContext';
import { InstantPicker } from '@/components/ui/InstantPicker';
import { isExactInstant } from '@/services/exactSystemTime';
import { Button } from '@/components/ui/button';
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from '@/components/ui/select';
import {
  AGILE_STRUCTURE_KINDS,
  agileStructureLabel,
  type AgileStructureKind,
} from '@/features/agile-governance/shared/domain/agileStructureKind';
import type { AgileEntityReference } from '@/features/agile-governance/shared/domain/agileCommon.types';
import { AgileRolePicker } from '@/features/agile-governance/shared/components/AgileRolePicker';
import { AgileStructurePicker } from '@/features/agile-governance/shared/components/AgileStructurePicker';
import { usePersonFunctionPolicy } from '@/shared/hooks/usePersonFunctionPolicy';
import { useActionExecutionPolicy } from '@/features/access-approval-policy/hooks/useActionExecutionPolicy';
import { combineOperationReasonPolicies, confirmOperationReason } from '@/shared/governed-operations/confirmOperationReason';
import { FormItem } from '@/shared/ui/FormLayout';
import { ActionModalLayout, type ActionModalStepView } from '@/shared/ui/Modal';
import { InlineCallout } from '@/shared/ui/InlineCallout';
import type { LogicalAccountRequirementDecision } from '@/shared/governed-operations/logicalAccountRequirement';
import { useEffect, useState } from 'react';
import type {
  PersonAgileAssignmentInput,
  PersonAgileRoleAssignmentDraft,
} from '../domain/personAgileAssignment.types';
import { hasAgileAssignmentConflict } from '../domain/personAgileAssignment.validation';
import { AgileAssignmentValidityWarning } from './AgileAssignmentValidityWarning';

export interface PersonAgileAssignmentModalProps {
  open: boolean;
  personId?: string | null;
  onClose: () => void;
  existingAssignments?: PersonAgileRoleAssignmentDraft[];
  isSubmitting?: boolean;
  onSubmit: (input: PersonAgileAssignmentInput) => Promise<boolean | void>;
  persisted?: boolean;
  onReviewAccounts?: (input: PersonAgileAssignmentInput) => Promise<LogicalAccountRequirementDecision[] | null>;
  accountResolutionSummary?: (decisions: LogicalAccountRequirementDecision[]) => string;
  accountReviewControl?: React.ReactNode;
  accountResolutionDirty?: boolean;
  accountStepView?: ActionModalStepView | null;
}

import { useUnsavedChangesGuard } from '@/shared/hooks/useUnsavedChangesGuard';

const ASSIGNMENT_MODES = [
  { value: 'Permanente', label: 'Permanente' },
  { value: 'Temporal', label: 'Temporal' },
  { value: 'Suplencia', label: 'Suplencia' },
  { value: 'Excepción', label: 'Excepción' },
];

export function PersonAgileAssignmentModal({
  open,
  personId,
  onClose,
  existingAssignments = [],
  isSubmitting = false,
  onSubmit,
  persisted = false,
  onReviewAccounts,
  accountResolutionSummary,
  accountReviewControl,
  accountResolutionDirty = false,
  accountStepView = null,
}: PersonAgileAssignmentModalProps) {
  const draft = useExclusionDraft();
  const policy = usePersonFunctionPolicy(open);
  const allowMultiple = policy.data?.allowMultipleSimultaneousPersonFunctions === true;

  const [kind, setKind] = useState<AgileStructureKind>('Squad');
  const canAssign = useResourcePermission(`Person.AssignAgileRoleIn${kind}`);
  const canManageExclusions = useResourcePermission('Person.ManageAccessExclusions');
  const [structure, setStructure] = useState<AgileEntityReference | null>(null);
  const [role, setRole] = useState<AgileEntityReference | null>(null);
  const [assignmentMode, setAssignmentMode] = useState<string>('Permanente');
  const [validFromDate, setValidFromDate] = useState('');
  const [initialValidFrom, setInitialValidFrom] = useState('');
  const [validToDate, setValidToDate] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [reason, setReason] = useState('');
  const [isConfirming, setIsConfirming] = useState(false);
  const isBusy = isSubmitting || isConfirming;
  const reasonExecutionPolicy = useActionExecutionPolicy({
    entityType: 'Person',
    operationType: `AssignAgileRoleIn${kind}`,
  });

  // Al abrir el modal, resetear formulario
  useEffect(() => {
    if (open) {
      draft.reset();
      setKind('Squad');
      setStructure(null);
      setRole(null);
      setAssignmentMode('Permanente');
      const initialFrom = new Date().toISOString();
      setValidFromDate(initialFrom); setInitialValidFrom(initialFrom);
      setValidToDate('');
      setError(null);
      setReason('');
    }
  }, [open]);

  const guard = useUnsavedChangesGuard(open && Boolean(kind !== 'Squad' || structure || role
    || assignmentMode !== 'Permanente' || validFromDate !== initialValidFrom || validToDate || reason || accountResolutionDirty),
    open && isBusy, { registerBeforeClose: false, blockStateChanges: true });
  const close = () => { void guard.discardThen(onClose); };

  // Al cambiar el kind, limpiar estructura y rol
  const handleKindChange = (nextKind: AgileStructureKind) => {
    void draft.replace(() => {
      setKind(nextKind);
      setStructure(null);
      setRole(null);
      setError(null);
    });
  };

  // Al cambiar la estructura, limpiar rol
  const handleStructureChange = (nextStructure: AgileEntityReference | null) => {
    void draft.replace(() => {
      setStructure(nextStructure);
      setRole(null);
      setError(null);
    });
  };

  const handleConfirm = async () => {
    if (!canAssign) {
      setError('No tenés permiso para asignar identidades en este tipo de estructura.');
      return;
    }
    if (isBusy) return;
    if (draft.invalid) { setError('Revisá las exclusiones y su motivo antes de continuar.'); return; }
    setError(null);

    if (!policy.data || policy.isError) {
      setError('No se pudo consultar la política de funciones. Intentá nuevamente.');
      return;
    }

    if (!structure) {
      setError('Debes seleccionar una estructura ágil.');
      return;
    }

    if (!role) {
      setError('Debes seleccionar un rol ágil para la estructura.');
      return;
    }

    const validFromStr = validFromDate;
    const validToStr = assignmentMode === 'Permanente' ? '' : validToDate;

    if (assignmentMode !== 'Permanente') {
      if (!validFromDate) {
        setError('Debes ingresar la fecha "desde" para una modalidad no permanente.');
        return;
      }
      if (!validToDate) {
        setError('Debes ingresar la fecha "hasta" para una modalidad no permanente.');
        return;
      }
    }

    if (validFromStr && validToStr && Date.parse(validToStr) <= Date.parse(validFromStr)) {
      setError('La fecha "hasta" no puede ser anterior a la fecha "desde".');
      return;
    }

    if (!isExactInstant(validFromDate) || (assignmentMode !== 'Permanente' && !isExactInstant(validToDate))) {
      setError('Seleccione fecha y hora exactas válidas para la asignación.');
      return;
    }
    const requestedFrom = validFromStr || new Date().toISOString();

    const hasConflict = hasAgileAssignmentConflict({
      existingAssignments,
      structureType: kind,
      structureId: structure.id,
      agileRoleId: role.id,
      requestedFrom,
      requestedTo: validToStr,
      allowMultiple,
    });

    if (hasConflict) {
      setError(
        allowMultiple
          ? 'La misma asignación de Rol Agile tiene vigencias superpuestas.'
          : 'La Identidad ya tiene un Rol Agile vigente o pendiente en esa estructura.',
      );
      return;
    }

    const input: PersonAgileAssignmentInput = {
      exclusions: draft.selection,
      kind,
      structure,
      role,
      assignmentMode,
      validFrom: validFromStr,
      validTo: validToStr,
    };

    setIsConfirming(true);
    try {
      let confirmedReason = '';
      let decisions: LogicalAccountRequirementDecision[] | undefined;
      if (persisted) {
        const reasonPolicy = combineOperationReasonPolicies([reasonExecutionPolicy]);
        if (!reasonPolicy) {
          setError('No se pudo consultar la política de Motivo. Intentá nuevamente.');
          return;
        }
        if (onReviewAccounts) {
          const reviewed = await onReviewAccounts(input);
          if (reviewed === null) return;
          decisions = reviewed;
        }
        const response = await confirmOperationReason('create', reasonPolicy, reason, setReason, {
          title: 'Asignar estructura Ágil',
          message: [`¿Asignar ${role.name} en ${structure.name}?`, accountResolutionSummary?.(decisions ?? [])].filter(Boolean).join('\n\n'),
          confirmLabel: 'Asignar',
        });
        if (response === null) return;
        confirmedReason = response;
      }
      const result = await onSubmit(persisted
        ? { ...input, reason: confirmedReason, logicalAccountDecisions: decisions } : input);
      if (result !== false) onClose();
    } catch (err) {
      setError(err instanceof Error ? err.message : 'No se pudo crear la asignación gobernada.');
    } finally {
      setIsConfirming(false);
    }
  };

  const isFormIncomplete =
    !structure ||
    !role ||
    !isExactInstant(validFromDate) || (assignmentMode !== 'Permanente' && !isExactInstant(validToDate));

  return (
    <ActionModalLayout
      open={open}
      onClose={close}
      title="Asignar estructura Ágil"
      subtitle="Registra la participación de la Identidad en una estructura ágil gobernada."
      maxWidth="w-full max-w-lg"
      modalHeight="auto"
      activeStepView={accountStepView}
      isSubmitting={isBusy}
      footer={
        <>
          {accountReviewControl}
          <Button
            type="button"
            variant="ghost"
            size="sm"
            onClick={close}
            disabled={isBusy}
          >
            Cancelar
          </Button>
          <Button
            type="button"
            variant="default"
            size="sm"
            disabled={isFormIncomplete || isBusy}
            onClick={handleConfirm}
          >
            Asignar
          </Button>
        </>
      }
    >
      <div className="space-y-4 py-1">
        {error && (
          <InlineCallout tone="danger" size="sm" className="mb-3">
            {error}
          </InlineCallout>
        )}

        {/* Tipo de estructura */}
        <FormItem label="Tipo de estructura" required>
          <Select
            value={kind}
            onValueChange={(val) => handleKindChange(val as AgileStructureKind)}
            disabled={isBusy}
          >
            <SelectTrigger className="w-full h-9 text-xs">
              <SelectValue placeholder="Seleccionar tipo de estructura" />
            </SelectTrigger>
            <SelectContent>
              {AGILE_STRUCTURE_KINDS.map((k) => (
                <SelectItem key={k} value={k}>
                  {agileStructureLabel(k)}
                </SelectItem>
              ))}
            </SelectContent>
          </Select>
        </FormItem>

        {/* Estructura Ágil (Selector con scroll infinito) */}
        <FormItem label={`${agileStructureLabel(kind)} de la Identidad`} required>
          <AgileStructurePicker
            kind={kind}
            value={structure}
            onChange={handleStructureChange}
            disabled={isBusy}
            placeholder={`Seleccionar ${agileStructureLabel(kind).toLowerCase()}`}
          />
        </FormItem>

        {/* Rol Ágil en la estructura (Selector con scroll infinito) */}
        <FormItem label="Rol Agile" required>
          <AgileRolePicker
            structureType={kind}
            structureId={structure?.id}
            value={role}
            onChange={next => { void draft.replace(() => setRole(next)); }}
            disabled={!structure || isBusy}
            placeholder={
              !structure
                ? 'Seleccioná una estructura primero'
                : 'Seleccionar Rol Agile habilitado'
            }
          />
        </FormItem>

        {/* Modalidad */}
        <FormItem label="Modalidad" required>
          <Select
            value={assignmentMode}
            onValueChange={setAssignmentMode}
            disabled={isBusy}
          >
            <SelectTrigger className="w-full h-9 text-xs">
              <SelectValue placeholder="Seleccionar modalidad" />
            </SelectTrigger>
            <SelectContent>
              {ASSIGNMENT_MODES.map((m) => (
                <SelectItem key={m.value} value={m.value}>
                  {m.label}
                </SelectItem>
              ))}
            </SelectContent>
          </Select>
        </FormItem>

        {/* Fechas de vigencia */}
        <FormItem label="Fecha y hora desde" required>
          <InstantPicker value={validFromDate} onChange={setValidFromDate} required disabled={isBusy} />
        </FormItem>
        {assignmentMode !== 'Permanente' && <FormItem label="Fecha y hora hasta (fin exclusivo)" required>
          <InstantPicker value={validToDate} onChange={setValidToDate} required disabled={isBusy} />
        </FormItem>}

        {open && structure && role && (assignmentMode === 'Permanente' || validToDate) && (
          <AgileAssignmentValidityWarning structureType={kind} structureId={structure.id} agileRoleId={role.id}
            validFrom={validFromDate} validTo={assignmentMode === 'Permanente' ? '' : validToDate} />
        )}

        {open && canManageExclusions && structure && role && validFromDate && <InlineExclusions draft={draft} disabled={isBusy}
          context={{ personId, origin: kind, structureId: String(structure.id), agileRoleId: String(role.id),
            validFrom: validFromDate, validTo: assignmentMode !== 'Permanente' && validToDate ? validToDate : undefined }} />}
        <p className="text-xs text-secondary-color leading-relaxed bg-muted/30 p-2.5 rounded-lg border border-soft mt-1">
          {allowMultiple
            ? 'La Identidad puede cumplir distintos roles en la estructura según la política global.'
            : 'La política global permite como máximo un rol activo por Identidad en cada estructura ágil.'}
        </p>
      </div>
    </ActionModalLayout>
  );
}

export default PersonAgileAssignmentModal;
