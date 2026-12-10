import { hasCampaignDefinitionChanges } from '../services/certificationDraftUpdate';
import type { GovernedModelTaskResult } from '@/shared/governed-operations/governedModelChangeFeedback';
import type { EnterpriseLookupItem } from '@/features/catalog/EnterpriseLookupPicker';
import { useSystemTimeZone } from '@/services/systemTimeZone';
import { notifyError, notifyInformation } from '@/shared/hooks/useToastNotification';
import { confirmOperationReason } from '@/shared/governed-operations/confirmOperationReason';
import { useActionExecutionPolicy } from '@/features/access-approval-policy/hooks/useActionExecutionPolicy';
import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import {
  CERTIFICATION_CAMPAIGN_STATUSES,
  newOrganizationalDimension,
  newTechnicalDimension,
  OrganizationalDimensionState,
  TechnicalDimensionState,
  type CampaignRow,
  type ExecutionMode,
  type PreviewResponse,
  type ScopeSide
} from '../certificationProcessModel';
import {
  isOrganizationalDimensionType,
  isTechnicalDimensionType,
  type CertificationScopeOrientation,
  type OrganizationalDimensionType,
  type TechnicalDimensionType,
} from '../certificationScopeDefinition';
import {
  draftToFormState,
  formStateToPayload,
  getInitialFormState,
  serializeDraftSignature,
  type CertificationFormState,
  type CertificationRecurrenceState,
} from '../domain/certificationDraftMapper';
import { certificationValidators, type WizardStepId } from '../domain/certificationValidators';
import { useCertificationCampaignMutations } from './useCertificationCampaignMutations';
import { useCertificationDraftQuery } from './useCertificationDraftQuery';
import { hasActiveGovernedEntityWork } from '@/shared/governed-operations/governedEntityState';
import type { ExecutionQueueItemReferenceDto } from '../domain/certificationExecution.types';
import { useAuth } from '@/features/auth/AuthContext';

export interface UseCertificationProcessFormProps {
  initialCampaign?: CampaignRow | null;
  mode?: 'edit' | 'clone';
  onComplete?: (completion?: CertificationProcessCompletion) => void | Promise<void>;
  onFocusStep?: (stepId: WizardStepId) => void;
}

export interface CertificationProcessCompletion {
  campaign: Pick<CampaignRow, 'id' | 'name'>;
  executionMode: ExecutionMode;
  job?: ExecutionQueueItemReferenceDto | null;
  governedTask?: GovernedModelTaskResult | null;
  startedAfter: Date;
}

export interface ScopeInvalidationResult<T> {
  nextDimensions: T[];
  totalRemoved: number;
  clearedEvent: { count: number } | null;
}

/**
 * Función pura que actualiza los items de una dimensión e invalida las dimensiones posteriores
 * cuando cambian los elementos incluidos de forma atómica.
 */
export function computeDimensionItemUpdate<T extends OrganizationalDimensionState | TechnicalDimensionState>(
  dimensions: T[],
  index: number,
  kind: 'included' | 'excluded',
  items: EnterpriseLookupItem[]
): ScopeInvalidationResult<T> {
  const currentDim = dimensions[index];
  if (!currentDim) {
    return { nextDimensions: dimensions, totalRemoved: 0, clearedEvent: null };
  }

  let shouldClearSubsequent = false;
  if (kind === 'included') {
    const prevIds = new Set(currentDim.includedItems.map((it) => it.id));
    const nextIds = new Set(items.map((it) => it.id));

    if (
      prevIds.size !== nextIds.size ||
      [...prevIds].some((id) => !nextIds.has(id))
    ) {
      shouldClearSubsequent = true;
    }
  }

  const isLast = index >= dimensions.length - 1;
  const doClear = shouldClearSubsequent && !isLast;
  let totalRemoved = 0;

  if (doClear) {
    for (let i = index + 1; i < dimensions.length; i++) {
      totalRemoved +=
        dimensions[i].includedItems.length + dimensions[i].excludedItems.length;
    }
  }

  const nextDimensions = dimensions.map((d, i) => {
    if (i === index) {
      return {
        ...d,
        [kind === 'included' ? 'includedItems' : 'excludedItems']: items,
      };
    }
    if (doClear && i > index) {
      return {
        ...d,
        includedItems: [],
        excludedItems: [],
      };
    }
    return d;
  }) as T[];

  return {
    nextDimensions,
    totalRemoved,
    clearedEvent: totalRemoved > 0 ? { count: totalRemoved } : null,
  };
}

/**
 * Función pura que conmuta includeDescendants e invalida las dimensiones posteriores
 * de forma atómica.
 */
export function computeDescendantsToggle(
  dimensions: OrganizationalDimensionState[],
  index: number,
  includeDescendants: boolean
): ScopeInvalidationResult<OrganizationalDimensionState> {
  const currentDim = dimensions[index];
  if (!currentDim || currentDim.type !== 'OrganizationUnit') {
    return { nextDimensions: dimensions, totalRemoved: 0, clearedEvent: null };
  }

  const prevVal =
    'includeDescendants' in currentDim ? currentDim.includeDescendants : true;
  if (prevVal === includeDescendants) {
    return { nextDimensions: dimensions, totalRemoved: 0, clearedEvent: null };
  }

  const isLast = index >= dimensions.length - 1;
  let totalRemoved = 0;
  if (!isLast) {
    for (let i = index + 1; i < dimensions.length; i++) {
      totalRemoved +=
        dimensions[i].includedItems.length + dimensions[i].excludedItems.length;
    }
  }

  const nextDimensions = dimensions.map((d, i) => {
    if (i === index) {
      return { ...d, includeDescendants };
    }
    if (!isLast && i > index) {
      return {
        ...d,
        includedItems: [],
        excludedItems: [],
      };
    }
    return d;
  });

  return {
    nextDimensions,
    totalRemoved,
    clearedEvent: totalRemoved > 0 ? { count: totalRemoved } : null,
  };
}

/**
 * Hook Controlador del Formulario de Campaña de Certificación.
 * Maneja el estado consolidado y desacoplado, validaciones con toast y mutaciones.
 */
export function useCertificationProcessForm({
  initialCampaign,
  mode,
  onComplete,
  onFocusStep,
}: UseCertificationProcessFormProps = {}) {
  const { currentSysUser } = useAuth();
  const systemTimeZoneQuery = useSystemTimeZone();
  const createReasonPolicy = useActionExecutionPolicy({ entityType: 'CertificationCampaign', operationType: 'Create' });
  const updateReasonPolicy = useActionExecutionPolicy({ entityType: 'CertificationCampaign', operationType: 'UpdateAttributes' });
  const scheduleReasonPolicy = useActionExecutionPolicy({ entityType: 'CertificationCampaign', operationType: 'Schedule' });
  const runReasonPolicy = useActionExecutionPolicy({ entityType: 'CertificationCampaign', operationType: 'RunManually' });
  const timeZoneIanaId = systemTimeZoneQuery.data?.ianaId;

  const effectiveMode: 'edit' | 'clone' = mode ?? 'edit';

  // Carga del borrador existente si viene una campaña para editar o clonar
  const campaignId = initialCampaign?.id ?? null;
  const draftQuery = useCertificationDraftQuery(campaignId, effectiveMode);

  const [formState, setFormState] = useState<CertificationFormState>(() =>
    getInitialFormState(timeZoneIanaId)
  );

  // Mapa de errores de validación por campo para resaltar bordes
  const [formErrors, setFormErrors] = useState<Record<string, boolean>>({});

  const baselineSignatureRef = useRef(serializeDraftSignature(formState));
  const baselinePayloadRef = useRef(formStateToPayload(formState));
  const hydratedDraftRef = useRef(false);
  const initializedTimeZoneRef = useRef(false);
  const primaryActionPendingRef = useRef(false);
  const draftOperationReasonRef = useRef('');
  const [isCompleting, setIsCompleting] = useState(false);
  const [isSaved, setIsSaved] = useState<boolean>(false);
  const [isCreatedAsNew, setIsCreatedAsNew] = useState<boolean>(false);

  const governedWorkActive = hasActiveGovernedEntityWork(initialCampaign);
  const canEdit = !governedWorkActive && (effectiveMode === 'clone' || isCreatedAsNew
    ? true
    : formState.editingCampaignId && formState.editingCampaignId !== campaignId
      ? true
      : draftQuery.draftData?.canEdit ?? initialCampaign?.canEdit ?? true);

  const editBlockReason = governedWorkActive
    ? 'La campaña tiene un cambio gobernado pendiente y no puede modificarse ni ejecutarse.'
    : effectiveMode === 'clone' || isCreatedAsNew
      ? ''
      : draftQuery.draftData?.editBlockReason ??
      initialCampaign?.editBlockReason ??
      'Sólo se pueden editar campañas en estado Borrador. Creá una nueva versión para conservar la historia.';

  const canManageCampaignsAfterTransfer = currentSysUser?.resourcePermissionKeys?.some(permission =>
    permission === 'CertificationCampaign.ManageWithinCompany' || permission === 'CertificationCampaign.ManageAcrossCompanies');
  const originalOwnerId = baselinePayloadRef.current.ownerPersonId;
  const ownerTransferLaunchBlock = formState.editingCampaignId && !formState.cloneOnly
    && originalOwnerId && formState.owner?.id && formState.owner.id !== originalOwnerId && !canManageCampaignsAfterTransfer
    ? 'Guardá el cambio de responsable como borrador. Después, la persona designada podrá ejecutar o programar según sus permisos.'
    : undefined;

  // Mutaciones desacopladas
  const mutations = useCertificationCampaignMutations();
  const [previewData, setPreviewData] = useState<PreviewResponse | null>(null);

  // Cada montaje representa una campaña y modo concretos. Se hidrata una sola vez para
  // que una respuesta tardía de zona horaria o una refetch no borre cambios del usuario.
  useEffect(() => {
    if (
      campaignId === null ||
      !draftQuery.draftData ||
      systemTimeZoneQuery.isLoading ||
      hydratedDraftRef.current
    ) return;

    const hydrated = draftToFormState(draftQuery.draftData, timeZoneIanaId);
    hydratedDraftRef.current = true;
    setFormState(hydrated);
    baselineSignatureRef.current = serializeDraftSignature(hydrated);
    baselinePayloadRef.current = structuredClone(formStateToPayload(hydrated));
    setIsSaved(true);
    setPreviewData(null);
    setFormErrors({});
  }, [
    campaignId,
    draftQuery.draftData,
    systemTimeZoneQuery.isLoading,
    timeZoneIanaId,
  ]);

  useEffect(() => {
    if (campaignId !== null || !timeZoneIanaId || initializedTimeZoneRef.current) return;
    initializedTimeZoneRef.current = true;
    if (serializeDraftSignature(formState) !== baselineSignatureRef.current) return;
    const defaults = getInitialFormState(timeZoneIanaId);
    const next = {
      ...formState,
      dueDate: defaults.dueDate,
      recurrence: defaults.recurrence,
    };
    baselineSignatureRef.current = serializeDraftSignature(next);
    baselinePayloadRef.current = structuredClone(formStateToPayload(next));
    setFormState(next);
  }, [campaignId, formState, timeZoneIanaId]);

  // Detección de cambios sin guardar
  const currentSignature = useMemo(() => serializeDraftSignature(formState), [formState]);
  const hasUnsavedChanges = baselineSignatureRef.current !== currentSignature;

  // Actualizador genérico de campos
  const updateField = useCallback(
    <K extends keyof CertificationFormState>(field: K, value: CertificationFormState[K]) => {
      setFormState((prev) => ({ ...prev, [field]: value }));
      setFormErrors((prev) => (prev[field as string] ? { ...prev, [field as string]: false } : prev));
      setPreviewData(null);
    },
    []
  );

  // Actualizador de recurrencia
  const updateRecurrence = useCallback(
    <K extends keyof CertificationRecurrenceState>(
      field: K,
      value: CertificationRecurrenceState[K]
    ) => {
      setFormState((prev) => ({
        ...prev,
        recurrence: {
          ...prev.recurrence,
          [field]: value,
        },
      }));
      setFormErrors((prev) => ({
        ...prev,
        [field as string]: false,
        recurrenceStartLocal: false,
        dueDate: false,
      }));
      setPreviewData(null);
    },
    []
  );

  // Manipulación de dimensiones
  const setOrientation = useCallback((orientation: CertificationScopeOrientation) => {
    setFormState((prev) => ({ ...prev, orientation }));
    setPreviewData(null);
  }, []);

  const setOrganizationalAll = useCallback((organizationalAll: boolean) => {
    setFormState((prev) => ({
      ...prev,
      organizationalAll,
      organizationalDimensions: organizationalAll
        ? prev.organizationalDimensions.map((d) => ({ ...d, includedItems: [] }))
        : prev.organizationalDimensions,
    }));
    setFormErrors((prev) => (prev.organizational ? { ...prev, organizational: false } : prev));
    setPreviewData(null);
  }, []);

  const setTechnicalAll = useCallback((technicalAll: boolean) => {
    setFormState((prev) => ({
      ...prev,
      technicalAll,
      technicalDimensions: technicalAll
        ? prev.technicalDimensions.map((d) => ({ ...d, includedItems: [] }))
        : prev.technicalDimensions,
    }));
    setFormErrors((prev) => (prev.technical ? { ...prev, technical: false } : prev));
    setPreviewData(null);
  }, []);

  const addDimension = useCallback(
    (side: ScopeSide, type?: OrganizationalDimensionType | TechnicalDimensionType | string) => {
      setFormState((prev) => {
        if (side === 'organizational') {
          const dimType = type && isOrganizationalDimensionType(type) ? type : 'OrganizationUnit';
          return {
            ...prev,
            organizationalDimensions: [
              ...prev.organizationalDimensions,
              newOrganizationalDimension(dimType),
            ],
          };
        }
        const dimType = type && isTechnicalDimensionType(type) ? type : 'TechnicalPlatform';
        return {
          ...prev,
          technicalDimensions: [
            ...prev.technicalDimensions,
            newTechnicalDimension(dimType),
          ],
        };
      });
      setPreviewData(null);
    },
    []
  );


  const removeDimension = useCallback((side: ScopeSide, index: number) => {
    setFormState((prev) => {
      if (side === 'organizational') {
        return {
          ...prev,
          organizationalDimensions: prev.organizationalDimensions.filter((_, i) => i !== index),
        };
      }
      return {
        ...prev,
        technicalDimensions: prev.technicalDimensions.filter((_, i) => i !== index),
      };
    });
    setPreviewData(null);
  }, []);

  const moveDimension = useCallback((side: ScopeSide, index: number, delta: number) => {
    setFormState((prev) => {
      if (side === 'organizational') {
        const list = [...prev.organizationalDimensions];
        const target = index + delta;
        if (target < 0 || target >= list.length) return prev;
        const [item] = list.splice(index, 1);
        list.splice(target, 0, item);
        return { ...prev, organizationalDimensions: list };
      }

      const list = [...prev.technicalDimensions];
      const target = index + delta;
      if (target < 0 || target >= list.length) return prev;
      const [item] = list.splice(index, 1);
      list.splice(target, 0, item);
      return { ...prev, technicalDimensions: list };
    });
    setPreviewData(null);
  }, []);

  const pendingClearedEventRef = useRef<{
    id: string;
    count: number;
  } | null>(null);
  const lastProcessedToastIdRef = useRef<string | null>(null);

  // Consumir el evento informativo de forma desacoplada y fuera del updater de setFormState
  useEffect(() => {
    if (!pendingClearedEventRef.current) return;
    const event = pendingClearedEventRef.current;
    if (lastProcessedToastIdRef.current === event.id) return;
    lastProcessedToastIdRef.current = event.id;

    const count = event.count;
    const message =
      count === 1
        ? 'Se limpió 1 selección posterior porque cambió el alcance anterior.'
        : `Se limpiaron ${count} selecciones posteriores porque cambió el alcance anterior.`;

    notifyInformation(message, undefined, 4500, 'scope-subsequent-cleared');
  });

  const updateDimensionItems = useCallback(
    (
      side: ScopeSide,
      index: number,
      kind: 'included' | 'excluded',
      items: EnterpriseLookupItem[]
    ) => {
      setFormState((prev) => {
        if (side === 'organizational') {
          const result = computeDimensionItemUpdate(
            prev.organizationalDimensions,
            index,
            kind,
            items
          );
          if (result.clearedEvent) {
            pendingClearedEventRef.current = {
              id: `${Date.now()}-${Math.random().toString(36).substring(2, 7)}`,
              count: result.clearedEvent.count,
            };
          }
          return {
            ...prev,
            organizationalDimensions: result.nextDimensions,
          };
        }

        const result = computeDimensionItemUpdate(
          prev.technicalDimensions,
          index,
          kind,
          items
        );
        if (result.clearedEvent) {
          pendingClearedEventRef.current = {
            id: `${Date.now()}-${Math.random().toString(36).substring(2, 7)}`,
            count: result.clearedEvent.count,
          };
        }
        return {
          ...prev,
          technicalDimensions: result.nextDimensions,
        };
      });

      setPreviewData(null);
    },
    []
  );

  const toggleDescendants = useCallback(
    (index: number, includeDescendants: boolean) => {
      setFormState((prev) => {
        const result = computeDescendantsToggle(
          prev.organizationalDimensions,
          index,
          includeDescendants
        );
        if (result.clearedEvent) {
          pendingClearedEventRef.current = {
            id: `${Date.now()}-${Math.random().toString(36).substring(2, 7)}`,
            count: result.clearedEvent.count,
          };
        }

        return {
          ...prev,
          organizationalDimensions: result.nextDimensions,
        };
      });

      setPreviewData(null);
    },
    []
  );

  // Operaciones de negocio
  const handleSaveDraft = useCallback(async () => {
    if (formState.editingCampaignId && !formState.cloneOnly && !canEdit) {
      notifyError(editBlockReason);
      return false;
    }

    const validation = certificationValidators.validateForSave(formState, timeZoneIanaId);
    if (!validation.isValid) {
      const errMap: Record<string, boolean> = {};
      Object.keys(validation.errors).forEach((k) => {
        errMap[k] = true;
      });
      setFormErrors((prev) => ({ ...prev, ...errMap }));
      if (validation.failedStepId) onFocusStep?.(validation.failedStepId);
      notifyError(validation.firstError || 'Revisá los datos y el alcance de la campaña.');
      return false;
    }

    const isCreate = !formState.editingCampaignId || formState.cloneOnly;
    const policy = isCreate ? createReasonPolicy : updateReasonPolicy;
    if (!policy.isReady || !policy.operationReasonMode) return false;
    const operationReason = await confirmOperationReason(isCreate ? 'create' : 'edit', {
      mode: policy.operationReasonMode,
      requiredByApproval: policy.operationReasonRequiredByApproval === true,
    }, draftOperationReasonRef.current, value => { draftOperationReasonRef.current = value; });
    if (operationReason === null) return false;

    try {
      const payload = formStateToPayload(formState);
      const isCloning = Boolean(formState.cloneOnly && formState.editingCampaignId);
      const result = isCloning
        ? await mutations.cloneMutation.mutateAsync({
          campaignId: formState.editingCampaignId!,
          payload,
          operationReason,
        })
        : await mutations.saveDraftMutation.mutateAsync({
          payload,
          campaignId: formState.editingCampaignId,
          original: baselinePayloadRef.current,
          operationReason,
        });
      if (result.governedTask?.executor === 'Api' && result.governedTask.applicationStatus !== 'Applied') {
        if (result.governedTask.applicationStatus !== 'PendingApproval') return false;
        baselineSignatureRef.current = serializeDraftSignature(formState);
        draftOperationReasonRef.current = '';
        return true;
      }
      const savedState: CertificationFormState = {
        ...formState,
        editingCampaignId: result.campaign.id ?? formState.editingCampaignId,
        rowVersion: result.campaign.rowVersion ?? formState.rowVersion,
        cloneOnly: false,
      };
      setIsCreatedAsNew(false);
      setFormState(savedState);
      baselineSignatureRef.current = serializeDraftSignature(savedState);
      baselinePayloadRef.current = structuredClone(formStateToPayload(savedState));
      setIsSaved(true);
      draftOperationReasonRef.current = '';
      return true;
    } catch (err: unknown) {
      const msg = err instanceof Error ? err.message : String(err || '');
      if (
        msg.includes('recurrencia') ||
        msg.includes('fecha programada') ||
        msg.includes('minuto actual') ||
        msg.includes('futura') ||
        msg.includes('programada')
      ) {
        onFocusStep?.('scheduling');
        setFormErrors((prev) => ({
          ...prev,
          recurrenceStartLocal: true,
          startLocal: true,
          dueDate: true,
        }));
      }
      return false;
    }
  }, [formState, mutations.saveDraftMutation, mutations.cloneMutation, onFocusStep, canEdit, editBlockReason, createReasonPolicy, updateReasonPolicy, timeZoneIanaId]);

  const handleCreateAsNew = useCallback(() => {
    const currentName = formState.campaignName.trim();
    const copiedName = currentName.endsWith('(Copia)')
      ? currentName
      : `${currentName} (Copia)`;

    const randomSuffix = Math.floor(1000 + Math.random() * 9000);
    const newCode = `CAMP-${randomSuffix}`;

    const newState: CertificationFormState = {
      ...formState,
      editingCampaignId: undefined,
      rowVersion: undefined,
      cloneOnly: false,
      status: CERTIFICATION_CAMPAIGN_STATUSES.Draft,
      campaignCode: newCode,
      campaignName: copiedName,
    };

    setIsCreatedAsNew(true);
    setFormState(newState);
    baselineSignatureRef.current = serializeDraftSignature(newState);
    baselinePayloadRef.current = structuredClone(formStateToPayload(newState));
    setIsSaved(false);
    setFormErrors({});

    notifyInformation(
      'Se copiaron los datos como una nueva alta.'
    );
  }, [formState]);

  const handleSaveAsNew = useCallback(async () => {
    if (!formState.editingCampaignId) return false;

    const validation = certificationValidators.validateBasicInfo(formState);
    if (!validation.isValid) {
      const errMap: Record<string, boolean> = {};
      Object.keys(validation.errors).forEach((k) => {
        errMap[k] = true;
      });
      setFormErrors((prev) => ({ ...prev, ...errMap }));
      if (validation.failedStepId) onFocusStep?.(validation.failedStepId);
      notifyError(validation.firstError || 'Completá los datos básicos.');
      return false;
    }

    if (formState.executionMode !== 'RunNow') {
      const schedulingValidation = certificationValidators.validateScheduling(formState, timeZoneIanaId);
      if (!schedulingValidation.isValid) {
        const errMap: Record<string, boolean> = {};
        Object.keys(schedulingValidation.errors).forEach((k) => {
          errMap[k] = true;
        });
        setFormErrors((prev) => ({ ...prev, ...errMap }));
        onFocusStep?.('scheduling');
        notifyError(schedulingValidation.firstError || 'Verificá los parámetros de programación.');
        return false;
      }
    }

    if (!createReasonPolicy.isReady || !createReasonPolicy.operationReasonMode) return false;
    const operationReason = await confirmOperationReason('create', {
      mode: createReasonPolicy.operationReasonMode,
      requiredByApproval: createReasonPolicy.operationReasonRequiredByApproval === true,
    }, draftOperationReasonRef.current, value => { draftOperationReasonRef.current = value; }, {
      title: 'Confirmar copia',
      message: '¿Quiere crear una nueva campaña con la información copiada?',
      confirmLabel: 'Crear',
    });
    if (operationReason === null) return false;

    try {
      const copiedState: CertificationFormState = formState.cloneOnly
        ? formState
        : {
          ...formState,
          campaignName: `${formState.campaignName.trim()} (Copia)`,
        };
      const payload = formStateToPayload(copiedState);
      const result = await mutations.cloneMutation.mutateAsync({
        campaignId: formState.editingCampaignId,
        payload,
        operationReason,
      });
      if (result.governedTask?.executor === 'Api' && result.governedTask.applicationStatus !== 'Applied') return false;
      const savedState: CertificationFormState = {
        ...copiedState,
        editingCampaignId: result.campaign.id,
        rowVersion: result.campaign.rowVersion,
        cloneOnly: false,
      };
      setFormState(savedState);
      baselineSignatureRef.current = serializeDraftSignature(savedState);
      baselinePayloadRef.current = structuredClone(formStateToPayload(savedState));
      setIsSaved(true);
      draftOperationReasonRef.current = '';
      return true;
    } catch (err: unknown) {
      const msg = err instanceof Error ? err.message : String(err || '');
      if (
        msg.includes('recurrencia') ||
        msg.includes('fecha programada') ||
        msg.includes('minuto actual') ||
        msg.includes('futura') ||
        msg.includes('programada')
      ) {
        onFocusStep?.('scheduling');
        setFormErrors((prev) => ({
          ...prev,
          recurrenceStartLocal: true,
          startLocal: true,
          dueDate: true,
        }));
      }
      return false;
    }
  }, [formState, mutations.cloneMutation, onFocusStep, createReasonPolicy, timeZoneIanaId]);

  const handleResolveAndPreview = useCallback(async () => {
    const dimensionsValidation = certificationValidators.validateDimensions(formState);
    if (!dimensionsValidation.isValid) {
      const errMap: Record<string, boolean> = {};
      Object.keys(dimensionsValidation.errors).forEach((k) => {
        errMap[k] = true;
      });
      setFormErrors((prev) => ({ ...prev, ...errMap }));
      onFocusStep?.('dimensions');
      notifyError(
        'Configurá las dimensiones de Población de Identidades y Frontera de Sistemas antes de generar la vista previa.'
      );
      return null;
    }

    try {
      const payload = formStateToPayload(formState);
      const result = await mutations.previewMutation.mutateAsync(payload);
      setPreviewData(result);
      setIsSaved(true);
      return result;
    } catch {
      return null;
    }
  }, [formState, mutations.cloneMutation, onFocusStep, createReasonPolicy]);

  const handlePrimaryAction = useCallback(async () => {
    if (primaryActionPendingRef.current) return false;

    const validation = certificationValidators.validateForSave(formState, timeZoneIanaId);
    if (!validation.isValid) {
      const errMap: Record<string, boolean> = {};
      Object.keys(validation.errors).forEach((k) => {
        errMap[k] = true;
      });
      setFormErrors(errMap);
      if (validation.failedStepId) onFocusStep?.(validation.failedStepId);
      notifyError(validation.firstError || 'Completá todos los campos requeridos.');
      return false;
    }

    if (formState.editingCampaignId && !formState.cloneOnly && !canEdit) {
      notifyError(editBlockReason);
      return false;
    }

    const payload = formStateToPayload(formState);
    const original = baselinePayloadRef.current;
    const editing = formState.editingCampaignId && !formState.cloneOnly;
    if (editing && (!original || !original.rowVersion)) {
      notifyError('Falta la versión del borrador. Volvé a abrirlo antes de continuar.');
      return false;
    }
    if (ownerTransferLaunchBlock) {
      notifyInformation(ownerTransferLaunchBlock);
      return false;
    }
    const saveDefinition = editing && original && hasCampaignDefinitionChanges(original, payload);
    const launchPolicy = formState.executionMode === 'RunNow' ? runReasonPolicy : scheduleReasonPolicy;
    const policies = saveDefinition ? [updateReasonPolicy, launchPolicy] : [launchPolicy];
    if (policies.some(policy => !policy.isReady || !policy.operationReasonMode)) return false;
    const reason = await confirmOperationReason(
      !formState.editingCampaignId || formState.cloneOnly ? 'create' : 'edit', {
        mode: policies.some(policy => policy.operationReasonMode === 'Required') ? 'Required'
          : policies.some(policy => policy.operationReasonMode === 'Optional') ? 'Optional' : 'Hidden',
        requiredByApproval: policies.some(policy => policy.operationReasonRequiredByApproval === true),
      }, '', () => {}, {
        message: `¿${formState.executionMode === 'RunNow' ? 'Ejecutar' : 'Programar'} la campaña ${formState.campaignName}?`,
        confirmLabel: formState.executionMode === 'RunNow' ? 'Ejecutar' : 'Programar',
      },
    );
    if (reason === null) return false;

    primaryActionPendingRef.current = true;
    setIsCompleting(true);
    try {
      if (!formState.editingCampaignId || formState.cloneOnly) {
        const startedAfter = new Date(Date.now() - 5_000);
        const response = await mutations.executeMutation.mutateAsync({
          payload: { ...payload, reason, ...(formState.cloneOnly ? { sourceCampaignId: formState.editingCampaignId ?? undefined } : {}) },
          mode: formState.executionMode,
        });
        baselineSignatureRef.current = serializeDraftSignature(formState);
        baselinePayloadRef.current = structuredClone(payload);
        setIsSaved(true);
        await onComplete?.({
          campaign: response.campaign,
          executionMode: formState.executionMode,
          job: response.job,
          governedTask: response.governedTask,
          startedAfter,
        });
        return true;
      }

      if (!saveDefinition) {
        await mutations.activateDraftMutation.mutateAsync({
          campaignId: formState.editingCampaignId,
          payload: { ...payload, rowVersion: original!.rowVersion, reason },
          mode: formState.executionMode,
        });
        baselineSignatureRef.current = serializeDraftSignature(formState);
        setIsSaved(true);
        await onComplete?.();
        return true;
      }

      const persisted = await mutations.saveDraftMutation.mutateAsync({
        campaignId: formState.editingCampaignId,
        payload,
        original,
        operationReason: reason,
        silent: true,
      });

      if (persisted.governedTask?.executor === 'Api' && persisted.governedTask.applicationStatus !== 'Applied') {
        if (persisted.governedTask.applicationStatus === 'PendingApproval') {
          notifyInformation('El borrador quedó pendiente de aprobación. Cuando se apruebe, podrás programarlo o ejecutarlo.');
          baselineSignatureRef.current = serializeDraftSignature(formState);
          await onComplete?.();
          return true;
        }
        notifyError(persisted.message);
        return false;
      }
      if (!persisted.campaign.rowVersion) {
        notifyError('El backend no devolvió la versión necesaria para activar la campaña.');
        return false;
      }

      const persistedState: CertificationFormState = {
        ...formState,
        editingCampaignId: persisted.campaign.id,
        rowVersion: persisted.campaign.rowVersion,
        cloneOnly: false,
      };
      setFormState(persistedState);
      baselineSignatureRef.current = serializeDraftSignature(persistedState);
      baselinePayloadRef.current = structuredClone(formStateToPayload(persistedState));
      setIsSaved(true);

      await mutations.activateDraftMutation.mutateAsync({
        campaignId: persisted.campaign.id,
        payload: { ...formStateToPayload(persistedState), reason },
        mode: persistedState.executionMode,
      });
      await onComplete?.();
      return true;
    } catch {
      return false;
    } finally {
      primaryActionPendingRef.current = false;
      setIsCompleting(false);
    }
  }, [
    canEdit,
    editBlockReason,
    ownerTransferLaunchBlock,
    formState,
    runReasonPolicy,
    scheduleReasonPolicy,
    updateReasonPolicy,
    mutations.activateDraftMutation,
    mutations.executeMutation,
    mutations.saveDraftMutation,
    onComplete,
    onFocusStep,
    timeZoneIanaId,
  ]);

  // Si los datos están completos o ya fue guardada
  const validateStep = useCallback(
    (stepId: string) => {
      if (stepId === 'basic-info') {
        const validation = certificationValidators.validateBasicInfo(formState);
        if (!validation.isValid) {
          const errMap: Record<string, boolean> = {};
          Object.keys(validation.errors).forEach((k) => {
            errMap[k] = true;
          });
          setFormErrors((prev) => ({ ...prev, ...errMap }));
          notifyError(validation.firstError || 'Completá los datos básicos de la campaña.');
          return false;
        }
      } else if (stepId === 'dimensions') {
        const validation = certificationValidators.validateDimensions(formState);
        if (!validation.isValid) {
          const errMap: Record<string, boolean> = {};
          Object.keys(validation.errors).forEach((k) => {
            errMap[k] = true;
          });
          setFormErrors((prev) => ({ ...prev, ...errMap }));
          notifyError(validation.firstError || 'Completá las dimensiones de alcance requeridas.');
          return false;
        }
      } else if (stepId === 'scheduling') {
        if (formState.executionMode !== 'RunNow') {
          const validation = certificationValidators.validateScheduling(formState, timeZoneIanaId);
          if (!validation.isValid) {
            const errMap: Record<string, boolean> = {};
            Object.keys(validation.errors).forEach((k) => {
              errMap[k] = true;
            });
            setFormErrors((prev) => ({ ...prev, ...errMap }));
            notifyError(validation.firstError || 'Verificá los parámetros de programación.');
            return false;
          }
        }
      }
      return true;
    },
    [formState, timeZoneIanaId]
  );

  const isReady = useMemo(() => {
    return (
      (isSaved && !hasUnsavedChanges) ||
      (certificationValidators.validateForSave(formState, timeZoneIanaId).isValid && Boolean(previewData))
    );
  }, [isSaved, hasUnsavedChanges, formState, previewData, timeZoneIanaId]);

  return {
    formState,
    formErrors,
    isInitialLoading:
      campaignId !== null && !hydratedDraftRef.current && (draftQuery.isLoading || systemTimeZoneQuery.isLoading),
    initialLoadError: hydratedDraftRef.current ? null : draftQuery.error,
    retryInitialLoad: draftQuery.refetch,
    isSaving: mutations.isSaving,
    isExecuting: mutations.isExecuting || isCompleting,
    isPreviewing: mutations.isPreviewing,
    previewData,
    isReady,
    hasUnsavedChanges,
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
    canEdit,
    editBlockReason,
    ownerTransferLaunchBlock,
    handleSaveDraft,
    handleSaveAsNew,
    handleCreateAsNew,
    handleResolveAndPreview,
    handlePrimaryAction,
    validateStep,
  };
}
