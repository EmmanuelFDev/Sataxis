import { useResourcePermission } from '@/features/auth/AuthContext';
import { useState } from 'react';
import { useLocation, useNavigate } from 'react-router-dom';
import { useQueryClient } from '@tanstack/react-query';
import { ArrowLeft } from 'lucide-react';
import { Button } from '@/components/ui/button';
import { PageContainer } from '@/shared/ui/PageContainer/PageContainer';
import { useToastNotification } from '@/shared/hooks/useToastNotification';
import { useActionExecutionPolicy } from '@/features/access-approval-policy/hooks/useActionExecutionPolicy';
import { confirmOperationReason } from '@/shared/governed-operations/confirmOperationReason';
import { formStateToPayload, type CertificationFormState } from '../domain/certificationDraftMapper';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { certificationProcessApi } from '../services/certificationProcessApi';
import { CertificationProcessPreviewView } from '../components/preview/CertificationProcessPreviewView';
import type { PreviewResponse } from '../certificationProcessModel';

export interface CertificationPreviewLocationState {
  campaignName: string;
  scopeSummary: string;
  includeAllOrg: boolean;
  includeAllTech: boolean;
  previewData: PreviewResponse;
  formState: CertificationFormState;
}

/**
 * Página de ruta directa para la Vista Previa de la Campaña de Certificación (/certification-process/preview).
 * Delega la renderización a CertificationProcessPreviewView.
 */
export function CertificationProcessPreviewPage() {
  const canReadCampaign = useResourcePermission('CertificationCampaign.Read');
  const canPreview = useResourcePermission('CertificationCampaign.Preview');
  if (!canReadCampaign || !canPreview) return <PageContainer><p role="status">No tenés permiso para previsualizar campañas.</p></PageContainer>;
  return <CertificationProcessPreviewContent />;
}

function CertificationProcessPreviewContent() {
  const canRun = useResourcePermission('CertificationCampaign.RunManually');
  const canSchedule = useResourcePermission('CertificationCampaign.Schedule');
  const location = useLocation();
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const { notifyPromise } = useToastNotification();
  const [isLaunching, setIsLaunching] = useState(false);
  const createReasonPolicy = useActionExecutionPolicy({ entityType: 'CertificationCampaign', operationType: 'Create' });
  const scheduleReasonPolicy = useActionExecutionPolicy({ entityType: 'CertificationCampaign', operationType: 'Schedule' });
  const runReasonPolicy = useActionExecutionPolicy({ entityType: 'CertificationCampaign', operationType: 'RunManually' });

  const state = location.state as CertificationPreviewLocationState | null;

  if (!state || !state.previewData) {
    return (
      <PageContainer>
        <div className="flex flex-col items-center justify-center min-h-[50vh] gap-3 p-8">
          <p className="text-sm text-secondary-color">
            No se encontraron datos de vista previa disponibles.
          </p>
          <Button variant="outline" size="sm" onClick={() => navigate('/certification-process')}>
            <ArrowLeft className="size-3.5 mr-1" />
            Volver al listado
          </Button>
        </div>
      </PageContainer>
    );
  }

  const {
    campaignName,
    scopeSummary,
    includeAllOrg,
    previewData: preview,
    formState,
  } = state;

  const canLaunch = formState.executionMode === 'RunNow' ? canRun : canSchedule;
  const handleLaunchCampaign = async () => {
    if (!canLaunch) return;
    const payload = formStateToPayload(formState);
    const mode = formState.executionMode;
    const policies = [createReasonPolicy, mode === 'RunNow' ? runReasonPolicy : scheduleReasonPolicy];
    if (policies.some(policy => !policy.isReady || !policy.operationReasonMode)) return;
    const reason = await confirmOperationReason('create', {
      mode: policies.some(policy => policy.operationReasonMode === 'Required') ? 'Required'
        : policies.some(policy => policy.operationReasonMode === 'Optional') ? 'Optional' : 'Hidden',
      requiredByApproval: policies.some(policy => policy.operationReasonRequiredByApproval === true),
    }, '', () => {}, {
      message: `¿${mode === 'RunNow' ? 'Ejecutar' : 'Programar'} la campaña ${campaignName}?`,
      confirmLabel: mode === 'RunNow' ? 'Ejecutar' : 'Programar',
    });
    if (reason === null) return;

    setIsLaunching(true);
    try {
      const result = await notifyPromise(
        certificationProcessApi.executeCampaign({ ...payload, reason }, mode),
        {
          loading: mode === 'RunNow'
            ? 'Lanzando campaña de certificación...'
            : 'Programando campaña de certificación...',
          success: (response) => response.message,
          errorMessage: 'Error al lanzar la campaña',
        },
        { title: 'Ejecución de Campaña' }
      );

      if (result) {
        await queryClient.invalidateQueries({
          queryKey: DOMAIN_QUERIES.certificationCampaigns.keys.table,
        });
        navigate('/certification-process');
      }
    } catch {
      // notifyPromise ya notificó el error devuelto por el backend
    } finally {
      setIsLaunching(false);
    }
  };

  return (
    <PageContainer>
      <CertificationProcessPreviewView
        campaignName={campaignName}
        scopeSummary={scopeSummary}
        includeAllOrg={includeAllOrg}
        previewData={preview}
        formState={formState}
        onBack={() => navigate(-1)}
        onLaunch={canLaunch ? handleLaunchCampaign : undefined}
        isLaunching={isLaunching}
      />
    </PageContainer>
  );
}

export default CertificationProcessPreviewPage;
