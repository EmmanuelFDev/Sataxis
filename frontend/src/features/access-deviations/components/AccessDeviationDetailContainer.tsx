import { useEffect, useState } from 'react';
import { AlertCircle, Box, FileText, KeyRound, Monitor, ShieldAlert, UserRound } from 'lucide-react';
import type { EntityId } from '@/shared/entityId';
import { ApiError } from '@/services/api';
import { Button } from '@/components/ui/button';
import { Drawer, DrawerContent } from '@/components/ui/drawer';
import { DetailHeader } from '@/shared/ui/DetailHeader';
import { InlineCallout } from '@/shared/ui/InlineCallout';
import { LabelAccordion, LinearPropertyRow } from '@/shared/ui/LabelAccordion/LabelAccordion';
import { SplitDetailHeader } from '@/shared/ui/SplitLayout/SplitDetailHeader';
import { useDetailTitle } from '@/shared/ui/SplitLayout/useDetailTitle';
import { accessDeviationTitle } from '../domain/accessDeviationPresentation';
import type { AccessDeviation } from '../domain/accessDeviationTypes';
import {
  certificationFindingResultLabel,
  type AccessDeviationCertificationContext,
} from '../domain/accessDeviationDetailContext';
import { useAccessDeviationQuery } from '../hooks/useAccessDeviationQuery';
import { useAccessDeviationMutations } from '../hooks/useAccessDeviationMutations';
import { AccessDeviationDetail } from './AccessDeviationDetail';

export interface AccessDeviationDetailContainerProps {
  deviationId: EntityId;
  certificationContext?: AccessDeviationCertificationContext;
  certificationRunId?: EntityId;
  initialDeviation?: AccessDeviation | null;
  asDrawer?: boolean;
  onClose?: () => void;
  className?: string;
}

export function AccessDeviationDetailContainer(props: AccessDeviationDetailContainerProps) {
  const query = useAccessDeviationQuery(String(props.deviationId));
  return <AccessDeviationDetailView {...props} query={query} />;
}

export function AccessDeviationDetailView({
  deviationId,
  certificationContext,
  certificationRunId,
  initialDeviation,
  asDrawer = false,
  onClose,
  className = '',
  query,
}: AccessDeviationDetailContainerProps & { query: ReturnType<typeof useAccessDeviationQuery> }) {
  const [maximized, setMaximized] = useState(false);
  const [remediationOpen, setRemediationOpen] = useState(false);
  const detailQuery = query;
  const mutations = useAccessDeviationMutations({ certificationRunId });

  useEffect(() => {
    setMaximized(false);
  }, [deviationId]);

  const handleClose = () => {
    if (!remediationOpen) onClose?.();
  };

  const deviation = detailQuery.data ?? initialDeviation ?? null;
  useDetailTitle(deviation?.key, deviation ? accessDeviationTitle(deviation) : undefined);

  const is404 = Boolean(
    detailQuery.error && (
      (detailQuery.error instanceof ApiError && detailQuery.error.status === 404)
      || detailQuery.error.message.includes('404')
      || detailQuery.error.message.toLowerCase().includes('no encontrado')
      || detailQuery.error.message.toLowerCase().includes('not found')
    ),
  );

  let body: React.ReactNode;

  if (detailQuery.isPending && !deviation) {
    body = (
      <div className="flex min-h-64 flex-1 flex-col items-center justify-center gap-3 p-8">
        <div className="size-6 animate-spin rounded-full border-2 border-primary border-t-transparent" />
        <span className="text-xs text-secondary-color">Cargando detalle del desvío...</span>
      </div>
    );
  } else if (detailQuery.isError && is404 && certificationContext) {
    const identityDetail = [
      certificationContext.historicalPersonName,
      certificationContext.employeeNumber,
      certificationContext.historicalAccountName,
      certificationContext.historicalApplicationName,
    ]
      .filter(Boolean)
      .join(' · ');

    body = (
      <div className={`flex h-full flex-col bg-background ${className}`}>
        <DetailHeader>
          <DetailHeader.Top>
            <DetailHeader.Identity>
              <DetailHeader.Avatar gradient="from-amber-400 via-orange-500 to-rose-500" />
              <DetailHeader.Headings>
                <DetailHeader.Title>{certificationContext.resultTitle || 'Detalle del desvío'}</DetailHeader.Title>
                <DetailHeader.Subtitle>
                  <span>{identityDetail || 'Registro histórico de certificación'}</span>
                </DetailHeader.Subtitle>
              </DetailHeader.Headings>
            </DetailHeader.Identity>
          </DetailHeader.Top>
        </DetailHeader>

        <div className="flex-1 overflow-y-auto p-4 space-y-4 sataxis-custom-scrollbar">
          <InlineCallout
            tone="warning"
            role="status"
            title="El estado operativo actual de este desvío ya no está disponible."
          >
            Se presenta únicamente el snapshot histórico capturado durante la ejecución de la campaña de certificación.
          </InlineCallout>

          <LabelAccordion title="Contexto de esta certificación" defaultOpen>
            {certificationContext.accessDisplayName && (
              <LinearPropertyRow label="Elemento evaluado" icon={<KeyRound className="size-3.5" />}>
                <span>{certificationContext.accessDisplayName}</span>
              </LinearPropertyRow>
            )}
            {certificationContext.findingType && (
              <LinearPropertyRow label="Resultado" icon={<FileText className="size-3.5" />}>
                <span>{certificationFindingResultLabel(certificationContext.findingType)}</span>
              </LinearPropertyRow>
            )}
            {certificationContext.employeeNumber && (
              <LinearPropertyRow label="Legajo evaluado" icon={<UserRound className="size-3.5" />}>
                <span>{certificationContext.employeeNumber}</span>
              </LinearPropertyRow>
            )}
            {certificationContext.accessCode && (
              <LinearPropertyRow label="Código del acceso" icon={<KeyRound className="size-3.5" />}>
                <span className="break-all">{certificationContext.accessCode}</span>
              </LinearPropertyRow>
            )}
            {certificationContext.explanation && (
              <LinearPropertyRow label="Explicación registrada" alignTop icon={<FileText className="size-3.5" />}>
                <span className="whitespace-pre-wrap break-words leading-relaxed">{certificationContext.explanation}</span>
              </LinearPropertyRow>
            )}
            {certificationContext.recommendationLabel && (
              <LinearPropertyRow label="Recomendación registrada" alignTop icon={<ShieldAlert className="size-3.5" />}>
                <span className="whitespace-pre-wrap break-words leading-relaxed">{certificationContext.recommendationLabel}</span>
              </LinearPropertyRow>
            )}
            {certificationContext.historicalPlatformName && (
              <LinearPropertyRow label="Plataforma histórica" icon={<Monitor className="size-3.5" />}>
                <span>{certificationContext.historicalPlatformName}</span>
              </LinearPropertyRow>
            )}
            {certificationContext.historicalApplicationName && (
              <LinearPropertyRow label="Aplicación histórica" icon={<Box className="size-3.5" />}>
                <span>{certificationContext.historicalApplicationName}</span>
              </LinearPropertyRow>
            )}
            {certificationContext.historicalRoleName && (
              <LinearPropertyRow label="Rol histórico" icon={<KeyRound className="size-3.5" />}>
                <span>{certificationContext.historicalRoleName}</span>
              </LinearPropertyRow>
            )}
            {certificationContext.historicalPermissionName && (
              <LinearPropertyRow label="Permiso histórico" icon={<KeyRound className="size-3.5" />}>
                <span>{certificationContext.historicalPermissionName}</span>
              </LinearPropertyRow>
            )}
          </LabelAccordion>
        </div>
      </div>
    );
  } else if (detailQuery.isError && !deviation) {
    body = (
      <div className={`flex h-full flex-col items-center justify-center gap-3 p-8 text-center ${className}`}>
        <div className="rounded-full bg-destructive/10 p-3 text-destructive">
          <AlertCircle className="size-6" />
        </div>
        <p className="max-w-md text-sm font-medium text-primary-color">
          {detailQuery.error.message || 'No se pudo cargar el detalle del desvío.'}
        </p>
        <div className="flex items-center gap-2">
          <Button type="button" variant="outline" size="sm" onClick={() => void detailQuery.refetch()}>
            Reintentar
          </Button>
          {onClose && (
            <Button type="button" variant="ghost" size="sm" onClick={onClose}>
              Cerrar
            </Button>
          )}
        </div>
      </div>
    );
  } else if (deviation) {
    body = (
      <AccessDeviationDetail
        deviation={deviation}
        certificationContext={certificationContext}
        isResolvingRecipient={mutations.isResolvingRecipient}
        isApplyingAction={mutations.isApplyingAction}
        onResolveRecipientAccount={mutations.resolveRecipientAccount}
        onApplyAction={async (dev, act, comment) => {
          await mutations.applyAction(dev, act, comment);
        }}
        onClose={onClose}
        onRemediationOpenChange={setRemediationOpen}
        className={className}
      />
    );
  } else {
    body = null;
  }

  if (asDrawer) {
    const title = (deviation ? accessDeviationTitle(deviation) : '') || (certificationContext ? 'Detalle del desvío' : 'Desvío de acceso');
    return (
      <Drawer open modal={!remediationOpen} onOpenChange={open => { if (!open) handleClose(); }} swipeDirection="right">
        <DrawerContent
          style={{
            width: maximized ? 'calc(100vw - 1rem)' : '72rem',
            maxWidth: maximized ? 'calc(100vw - 1rem)' : '94vw',
          }}
          className="m-2 flex flex-col overflow-hidden rounded-2xl border border-soft bg-[#fffefe] p-0 shadow-2xl outline-none"
        >
          <SplitDetailHeader
            title={title}
            isDrawer
            isMaximized={maximized}
            layoutMode={maximized ? 'split' : 'drawer'}
            onToggleExpand={() => setMaximized(v => !v)}
            onClose={handleClose}
          />
          <div className="flex min-h-0 flex-1 flex-col bg-background">
            {body}
          </div>
        </DrawerContent>
      </Drawer>
    );
  }

  return <>{body}</>;
}

export default AccessDeviationDetailContainer;
