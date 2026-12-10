import { useState, useEffect, useRef, type FormEvent } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { getCompany, saveCompany } from "../api/companyRepository";
import { ApiError } from '@/services/api';
import { EMPTY_COMPANY_FORM } from "../constants";
import { mapCompanyToForm } from "../domain/mappers/companyMapper";
import type { Company, CompanyForm } from "../domain/types/companyTypes";
import { useCompanyFormValidation } from "./useCompanyFormValidation";
import useToastNotification from "@/shared/hooks/useToastNotification";
import { confirmOperationReason } from '@/shared/governed-operations/confirmOperationReason';
import { DOMAIN_QUERIES } from "@/shared/constants/queryKeys";
import isEqual from 'lodash.isequal';
import { useUnsavedChangesGuard } from '@/shared/hooks/useUnsavedChangesGuard';
import { governedModelTaskFeedback } from '@/shared/governed-operations/governedModelChangeFeedback';
import { governedOperationItemRefreshQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import { useActionExecutionPolicy } from '@/features/access-approval-policy/hooks/useActionExecutionPolicy';

const companyQueryKey = DOMAIN_QUERIES.companies.keys.item("current");

export function useCompanyInfoPage() {
  const queryClient = useQueryClient();
  const { notifyError, notifySuccess } = useToastNotification();
  const [form, setForm] = useState<CompanyForm>(EMPTY_COMPANY_FORM);
  const [editBase, setEditBase] = useState<Company | null>(null);
  const [reason, setReason] = useState('');
  const [reasonError, setReasonError] = useState('');
  const [confirming, setConfirming] = useState(false);
  const confirmationPending = useRef(false);
  const policy = useActionExecutionPolicy({ entityType: 'Company', operationType: editBase?.creationPending ? 'Create' : 'UpdateAttributes' });

  const validation = useCompanyFormValidation();

  const { data: company = null, isLoading, isError } = useQuery({
    queryKey: companyQueryKey,
    queryFn: getCompany,
    ...DOMAIN_QUERIES.companies.item,
    meta: governedOperationItemRefreshQueryMeta<Company>('Company'),
  });

  const changed = !isEqual(form, editBase ? mapCompanyToForm(editBase) : EMPTY_COMPANY_FORM);
  const hasPendingDraft = changed || reason.length > 0;

  useEffect(() => {
    if (hasPendingDraft) return;
    if (company) {
      setForm(mapCompanyToForm(company));
      setEditBase(company);
      return;
    }

    if (!isLoading && !isError) {
      setForm(EMPTY_COMPANY_FORM);
      setEditBase(null);
    }
  }, [company, hasPendingDraft, isError, isLoading]);

  const saveMutation = useMutation({
    mutationFn: (submission: { base: Company; form: CompanyForm; reason: string }) => saveCompany(submission.base, submission.form, submission.reason),
    onSuccess: async (saved) => {
      queryClient.setQueryData(companyQueryKey, saved.company);
      setForm(mapCompanyToForm(saved.company));
      setEditBase(saved.company);
      setReason('');
      validation.clearErrors();
      await queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.companies.keys.domain });
      notifySuccess(saved.task ? governedModelTaskFeedback(saved.task) : "Información de la empresa guardada correctamente.");
    },
    onError: (reason) => {
      const message =
        reason instanceof Error
          ? reason.message
          : "No se pudo guardar la información de la empresa.";
      const conflict = reason instanceof ApiError && reason.status === 409;
      notifyError(conflict ? `${message} Se conservó el borrador con la versión original.` : message);
    },
  });

  const guard = useUnsavedChangesGuard(hasPendingDraft, saveMutation.isPending || confirming);

  function cancelChanges() {
    return guard.discardThen(() => {
      saveMutation.reset();
      setForm(editBase ? mapCompanyToForm(editBase) : EMPTY_COMPANY_FORM);
      setReason('');
      setReasonError('');
      validation.clearErrors();
    });
  }

  function updateForm(field: keyof CompanyForm, value: string) {
    if (saveMutation.isError) saveMutation.reset();
    setForm((previous) => ({ ...previous, [field]: value }));
    validation.clearFieldError(field);
  }

  async function submit(event?: FormEvent): Promise<boolean> {
    if (event) {
      event.preventDefault();
    }
    if (confirmationPending.current || saveMutation.isPending) return false;
    if (!changed) return false;
    const isValid = validation.validate(form);
    if (!isValid) {
      notifyError("Por favor revise los campos requeridos del formulario.");
      return false;
    }
    if (!editBase) {
      notifyError("No existe la Empresa predeterminada de la instalación.");
      return false;
    }

    if (!policy.isReady || !policy.operationReasonMode) {
      notifyError('No se pudo confirmar la política del cambio. Vuelva a intentarlo cuando esté disponible.');
      return false;
    }
    confirmationPending.current = true;
    setConfirming(true);
    try {
      const confirmedReason = await confirmOperationReason('edit', {
        mode: policy.operationReasonMode ?? 'Hidden',
        requiredByApproval: policy.operationReasonRequiredByApproval === true,
      }, reason, setReason);
      if (confirmedReason === null) return false;
      await saveMutation.mutateAsync({ base: editBase, form: { ...form }, reason: confirmedReason });
      return true;
    } catch {
      return false;
    } finally {
      confirmationPending.current = false;
      setConfirming(false);
    }
  }

  return {
    cancelChanges,
    changed,
    company,
    blocker: saveMutation.error instanceof ApiError && saveMutation.error.status === 409
      ? saveMutation.error.payload?.blockingOperation : null,
    fieldErrors: validation.fieldErrors,
    form,
    isLoading,
    isError,
    isSaving: saveMutation.isPending || confirming,
    submit,
    updateForm,
    reason,
    reasonError,
    reasonPolicy: policy.isReady && policy.operationReasonMode ? { mode: policy.operationReasonMode,
      requiredByApproval: policy.operationReasonRequiredByApproval === true } : null,
    setReason: (value: string) => { setReason(value); setReasonError(''); },
  };
}
