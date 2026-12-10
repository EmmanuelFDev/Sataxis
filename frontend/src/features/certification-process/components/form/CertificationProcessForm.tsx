import { useResourcePermission } from '@/features/auth/AuthContext';
import { Button } from '@/components/ui/button';
import { confirmDiscardUnsavedChanges } from '@/shared/forms/confirmDiscardUnsavedChanges';
import { Pill } from '@/shared/ui/Pill/Pill';
import { SplitLayoutContext } from '@/shared/ui/SplitLayout/SplitLayoutContext';
import { Wizard, type StepItem, type WizardRef } from '@/shared/ui/Stepper/Stepper';
import {
  Calendar,
  FileCheck,
  Layers,
  Loader2,
  Sliders
} from 'lucide-react';
import { useCallback, useContext, useEffect, useMemo, useRef } from 'react';
import { useNavigate } from 'react-router-dom';
import type { CampaignRow, PreviewResponse } from '../../certificationProcessModel';
import type { CertificationFormState } from '../../domain/certificationDraftMapper';
import type { WizardStepId } from '../../domain/certificationValidators';
import {
  useCertificationProcessForm,
  type CertificationProcessCompletion,
} from '../../hooks/useCertificationProcessForm';
import { BasicInfoStep } from './steps/BasicInfoStep';
import { ConfirmationStep } from './steps/ConfirmationStep';
import { DimensionsStep } from './steps/DimensionsStep';
import { SchedulingStep } from './steps/SchedulingStep';
import { PageHeader } from '@/shared/ui/PageHeader/PageHeader';
import { InlineCallout } from '@/shared/ui/InlineCallout';
import { OperationalAlerts } from '@/shared/ui/OperationalAlerts';
import { useUnsavedChangesBeforeUnload } from '@/shared/hooks/useUnsavedChangesBeforeUnload';

export interface CertificationProcessFormProps {
  initialData?: CampaignRow | null;
  mode?: 'edit' | 'clone';
  viewMode?: 'horizontal' | 'timeline';
  onComplete?: (completion?: CertificationProcessCompletion) => void;
  onNavigatePreview?: (
    preview: PreviewResponse,
    formState: CertificationFormState,
    onLaunch: (() => Promise<boolean>) | null
  ) => void;
}

/**
 * Formulario orquestador Wizard en 4 Pasos para Campañas de Certificación.
 * Desacoplado, utiliza el patrón de layout moderno y Wizard Enterprise.
 */
export function CertificationProcessForm({
  initialData,
  mode = 'edit',
  viewMode = 'horizontal',
  onComplete,
  onNavigatePreview,
}: CertificationProcessFormProps) {
  const mayCreate = useResourcePermission('CertificationCampaign.Create');
  const mayEdit = useResourcePermission('CertificationCampaign.UpdateAttributes');
  const mayPreview = useResourcePermission('CertificationCampaign.Preview');
  const mayRun = useResourcePermission('CertificationCampaign.RunManually');
  const maySchedule = useResourcePermission('CertificationCampaign.Schedule');
  const navigate = useNavigate();
  const wizardRef = useRef<WizardRef>(null);
  const mountedRef = useRef(false);
  const governedOperations = initialData?.governedOperations ?? [];

  useEffect(() => {
    mountedRef.current = true;
    return () => { mountedRef.current = false; };
  }, []);

  const handleFocusStep = useCallback((stepId: WizardStepId) => {
    wizardRef.current?.goToStep(stepId);
  }, []);

  const {
    formState,
    formErrors,
    isInitialLoading,
    initialLoadError,
    retryInitialLoad,
    isSaving,
    isExecuting,
    isPreviewing,
    previewData,
    hasUnsavedChanges,
    canEdit: definitionEditable,
    editBlockReason: definitionBlockReason,
    ownerTransferLaunchBlock,
    updateField,
    updateRecurrence,
    setOrientation,
    setOrganizationalAll,
    setTechnicalAll,
    addDimension,
    removeDimension,
    moveDimension,
    updateDimensionItems,
    toggleDescendants,
    handleSaveDraft,
    handleCreateAsNew,
    handleResolveAndPreview,
    handlePrimaryAction,
    validateStep,
  } = useCertificationProcessForm({
    initialCampaign: initialData,
    mode,
    onComplete,
    onFocusStep: handleFocusStep,
  });

  const splitLayout = useContext(SplitLayoutContext);
  const confirmDiscardChanges = useCallback(async () => {
    if (!hasUnsavedChanges || isSaving || isExecuting) return true;

    return confirmDiscardUnsavedChanges();
  }, [hasUnsavedChanges, isExecuting, isSaving]);
  const confirmDiscardChangesRef = useRef(confirmDiscardChanges);
  confirmDiscardChangesRef.current = confirmDiscardChanges;
  const stableBeforeClose = useCallback(
    () => confirmDiscardChangesRef.current(),
    []
  );

  useEffect(() => {
    splitLayout?.registerBeforeClose(stableBeforeClose);
    return () => splitLayout?.registerBeforeClose(null);
  }, [splitLayout, stableBeforeClose]);

  useUnsavedChangesBeforeUnload(hasUnsavedChanges, isSaving || isExecuting);

  const canWriteDefinition = initialData && mode === 'edit' ? mayEdit : mayCreate;
  const canEdit = definitionEditable && canWriteDefinition;
  const editBlockReason = definitionBlockReason || 'Tu rol sólo permite consultar esta campaña.';
  const maySubmit = formState.executionMode === 'RunNow' ? mayRun : maySchedule;

  const handleBeforeNext = useCallback(
    (_currentStepIndex: number, currentStep: StepItem) => {
      if (!canEdit) return true;
      return validateStep(String(currentStep.id));
    },
    [canEdit, validateStep]
  );

  const handlePreviewClick = async () => {
    if (!mayPreview) return;
    let activePreview = previewData;
    if (!activePreview) {
      activePreview = await handleResolveAndPreview();
    }

    if (!mountedRef.current || !activePreview) return;

    if (onNavigatePreview) {
      onNavigatePreview(activePreview, formState,
        maySubmit && canEdit && !ownerTransferLaunchBlock ? handlePrimaryAction : null);
      return;
    }

    navigate('/certification-process/preview', {
      state: {
        campaignName: formState.campaignName || 'Campaña de certificación',
        scopeSummary: `${formState.campaignName} · Origen y alcance multidimensional`,
        includeAllOrg: formState.organizationalAll,
        includeAllTech: formState.technicalAll,
        previewData: activePreview,
        formState,
      },
    });
  };


  const handleSaveDraftAndClose = useCallback(async () => {
    const saved = await handleSaveDraft();
    if (saved) onComplete?.();
  }, [handleSaveDraft, onComplete]);

  const primaryActionLabel = isSaving || isExecuting
    ? 'Procesando...'
    : formState.executionMode === 'RunNow' ? 'Guardar y ejecutar' : 'Guardar y programar';

  const wizardSteps: StepItem[] = useMemo(
    () => [
      {
        id: 'basic-info',
        title: 'Datos Básicos',
        description: 'Identificación, propósito y responsable de la campaña',
        icon: <Sliders className="size-4" />,
        content: (
          <fieldset disabled={!canEdit} className={!canEdit ? 'contents opacity-95' : 'contents'}>
            <BasicInfoStep
              formState={formState}
              formErrors={formErrors}
              disabled={!canEdit}
              onFieldChange={updateField}
            />
          </fieldset>
        ),
      },
      {
        id: 'dimensions',
        title: 'Dimensiones de Alcance',
        description: 'Cadena de intersección organizacional y técnica',
        icon: <Layers className="size-4" />,
        badge: (
          <Pill size="xs" variant="default">
            {formState.organizationalDimensions.length +
              formState.technicalDimensions.length}{' '}
            Dimensiones
          </Pill>
        ),
        content: (
          <fieldset disabled={!canEdit} className={!canEdit ? 'contents opacity-95' : 'contents'}>
            <DimensionsStep
              formState={formState}
              formErrors={formErrors}
              disabled={!canEdit}
              onOrientationChange={setOrientation}
              onOrganizationalAllChange={setOrganizationalAll}
              onTechnicalAllChange={setTechnicalAll}
              onAddDimension={addDimension}
              onRemoveDimension={removeDimension}
              onMoveDimension={moveDimension}
              onDimensionItemsChange={updateDimensionItems}
              onDescendantsChange={toggleDescendants}
            />
          </fieldset>
        ),
      },
      {
        id: 'scheduling',
        title: 'Programación y Políticas',
        description: 'Fecha de ejecución, modo de lanzamiento y criterio de cierre',
        icon: <Calendar className="size-4" />,
        content: (
          <fieldset disabled={!canEdit} className={!canEdit ? 'contents opacity-95' : 'contents'}>
            <SchedulingStep
              formState={formState}
              formErrors={formErrors}
              disabled={!canEdit}
              onExecutionModeChange={(mode) => updateField('executionMode', mode)}
              onDueDateChange={(dateStr) => updateField('dueDate', dateStr)}
              onRequireFullDecisionChange={(req) => updateField('requireFullDecision', req)}
              onRecurrenceChange={updateRecurrence}
            />
          </fieldset>
        ),
      },
      {
        id: 'confirmation',
        title: 'Confirmación y Universo',
        description: 'Métricas consolidadas, resumen final y resolución',
        icon: <FileCheck className="size-4" />,
        content: (
          <ConfirmationStep
            formState={formState}
            previewData={previewData}
            isPreviewing={isPreviewing}
            onResolve={mayPreview ? handlePreviewClick : undefined}
            onViewPreview={mayPreview ? handlePreviewClick : undefined}
          />
        ),
      },
    ],
    [
      formState,
      formErrors,
      canEdit,
      updateField,
      updateRecurrence,
      setOrientation,
      setOrganizationalAll,
      setTechnicalAll,
      addDimension,
      removeDimension,
      moveDimension,
      updateDimensionItems,
      toggleDescendants,
      previewData,
      isPreviewing,
      handlePreviewClick,
      mayPreview,
    ]
  );

  if (isInitialLoading) {
    return (
      <div className="flex flex-1 items-center justify-center h-full w-full max-w-7xl mx-auto p-6">
        <Loader2 className='animate-spin h-8 w-8 text-placeholder-color'></Loader2>
      </div>
    );
  }

  if (initialLoadError) {
    return (
      <div className="flex flex-1 h-full w-full max-w-7xl mx-auto flex-col items-center justify-center gap-4 p-6 text-center">
        <div className="max-w-lg rounded-xl border border-rose-200 bg-rose-50 p-4 text-sm text-rose-700">
          {initialLoadError.message}
        </div>
        <Button type="button" variant="outline" onClick={() => void retryInitialLoad()}>
          Reintentar carga
        </Button>
      </div>
    );
  }

  return (
    <div className="flex flex-col gap-6 p-6 max-w-7xl mx-auto w-full animate-in fade-in duration-150">
      {/* Cabecera del Wizard */}
      <PageHeader
        eyebrow={
          <div className="flex items-center gap-2">
            <span className="text-xs font-bold uppercase tracking-wider text-secondary-color">
              Certificación de Accesos
            </span>
            {!canEdit && (
              <Pill variant="slate" size="xs">
                Sólo lectura
              </Pill>
            )}
          </div>
        }
        title={
          <div className="flex items-center gap-2">
            <h1 className='text-lg'>
              {formState.campaignName || 'Nueva campaña de certificación'}
            </h1>
          </div>
        }
        description={
          <p className="text-xs text-secondary-color max-w-2xl">
            Proceso de <strong>auditoría de cumplimiento</strong> que
            intersecciona <strong>la población de identidades</strong> con el alcance de la <strong>frontera técnica</strong>, generando órdenes de revisión únicamente sobre los
            privilegios efectivos que coinciden en ambos criterios.
          </p>
        }
      >

      </PageHeader>

      {/* Franja de aviso en modo sólo lectura */}
      {!canEdit && (
        <InlineCallout tone="warning" title="Modo de sólo lectura">
          {editBlockReason}
        </InlineCallout>
      )}
      {canEdit && ownerTransferLaunchBlock && (
        <InlineCallout tone="warning" title="Cambio de responsable">
          {ownerTransferLaunchBlock}
        </InlineCallout>
      )}

      {/* Orquestador Wizard */}
      <Wizard
        ref={wizardRef}
        steps={wizardSteps}
        orientation={viewMode}
        onBeforeNext={handleBeforeNext}
        onComplete={async () => { if (canEdit && maySubmit) await handlePrimaryAction(); }}
        finishLabel={primaryActionLabel}
        showFinish={canWriteDefinition && maySubmit && !ownerTransferLaunchBlock}
        finishDisabled={
          isSaving ||
          isExecuting ||
          !canEdit || !maySubmit
        }
        extraActions={canWriteDefinition || (mayCreate && formState.editingCampaignId && !formState.cloneOnly) ? (
          <div className="flex items-center gap-2">
            {mayCreate && formState.editingCampaignId && !formState.cloneOnly && (
              <Button
                type="button"
                variant="ghost"
                size="xs"
                title="Crear una copia del registro actual"
                onClick={handleCreateAsNew}
              >
                Crear copia
              </Button>
            )}

            {canWriteDefinition && <Button
              type="button"
              variant="ghost"
              size="xs"
              disabled={isSaving || !canEdit}
              title={!canEdit ? editBlockReason : undefined}
              onClick={handleSaveDraftAndClose}
            >
              {formState.editingCampaignId && !formState.cloneOnly ? 'Guardar cambios' : 'Guardar borrador'}
            </Button>}
          </div>
        ) : undefined}
      />
      <OperationalAlerts
        governedOperations={governedOperations}
        pendingOperations={initialData?.pendingOperations}
      />
    </div>
  );
}
