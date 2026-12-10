import { useResourcePermission } from '@/features/auth/AuthContext';
import { SHOW_ORPHAN_REFERENCES } from '@/shared/constants/orphanPresentation';
import { SHOW_FORBIDDEN_REFERENCES } from '@/shared/constants/forbiddenPresentation';
import { useState, useEffect } from 'react';
import {
  Download,
  Loader2,
  MessageSquare,
  Paperclip,
  X,
} from 'lucide-react';
import { formatUtcInSystemTimeZone } from '@/services/systemTimeZone';
import { Button } from '@/components/ui/button';
import { Pill } from '@/shared/ui/Pill/Pill';
import { InlineCallout } from '@/shared/ui/InlineCallout';
import { CommentInput } from '@/shared/ui/CommentInput';
import { useToastNotification } from '@/shared/hooks/useToastNotification';
import type {
  CertificationItemAnnotation,
} from '../domain/certificationHierarchy.types';
import type { CertificationReviewAccess } from '../domain/certificationAccessReview.types';
import { certificationHierarchyRepository } from '../api/certificationHierarchyRepository';
import { TechnicalResolutionDetail } from './TechnicalResolutionDetail';

export interface CertificationAnnotationsProps {
  runId: string;
  itemId: string;
  access: CertificationReviewAccess;
  maxEvidenceAttachmentBytes?: number;
  ianaTimeZone: string;
  onClose: () => void;
}
function getInitials(name?: string): string {
  if (!name || !name.trim()) return 'US';
  const clean = name.trim();
  const parts = clean.split(/\s+/);
  if (parts.length === 1) {
    return clean.slice(0, 2).toUpperCase();
  }
  return (parts[0][0] + parts[parts.length - 1][0]).toUpperCase();
}
function formatRelativeOrAbsoluteDate(dateIso: string, ianaTimeZone: string): string {
  try {
    const date = new Date(dateIso);
    const now = new Date();
    const diffMs = now.getTime() - date.getTime();

    if (diffMs < 60 * 1000 && diffMs >= -30 * 1000) {
      return 'justo ahora';
    }
    const diffMinutes = Math.floor(diffMs / (60 * 1000));
    if (diffMinutes < 60) {
      return `hace ${diffMinutes} min`;
    }
    const diffHours = Math.floor(diffMinutes / 60);
    if (diffHours < 24) {
      return `hace ${diffHours} h`;
    }
    const diffDays = Math.floor(diffHours / 24);
    if (diffDays <= 7) {
      return `hace ${diffDays} d`;
    }
    return formatUtcInSystemTimeZone(dateIso, ianaTimeZone);
  } catch {
    return formatUtcInSystemTimeZone(dateIso, ianaTimeZone);
  }
}

function formatFileSize(value: number) {
  if (value < 1024) return `${value} B`;
  if (value < 1024 * 1024) return `${(value / 1024).toLocaleString('es-AR', { maximumFractionDigits: 1 })} KB`;
  return `${(value / (1024 * 1024)).toLocaleString('es-AR', { maximumFractionDigits: 1 })} MB`;
}

function downloadBlobAttachment(blob: Blob, fileName: string) {
  const blobUrl = URL.createObjectURL(blob);
  const link = document.createElement('a');
  link.href = blobUrl;
  link.download = fileName || 'evidencia';
  document.body.appendChild(link);
  link.click();
  link.remove();
  URL.revokeObjectURL(blobUrl);
}

function comparisonLabel(value: string) {
  return (
    ({
      Compliant: 'Conforme',
      Missing: 'Faltante',
      Excess: 'Excesivo',
      Forbidden: SHOW_FORBIDDEN_REFERENCES ? 'Prohibido' : 'Desvío registrado',
      Orphan: SHOW_ORPHAN_REFERENCES ? 'Huérfano' : 'Desvío registrado',
      Unmapped: 'Sin correspondencia',
      NotApplicable: 'No aplicable',
      NotEvaluable: 'No evaluable',
    } as Record<string, string>)[value] ||
    value ||
    'Sin resultado'
  );
}

export function CertificationAnnotations({
  runId,
  itemId,
  access,
  maxEvidenceAttachmentBytes = 50 * 1024 * 1024,
  ianaTimeZone,
  onClose,
}: CertificationAnnotationsProps) {
  const canAnnotate = useResourcePermission('CertificationCampaignRun.Annotate');
  const [annotations, setAnnotations] = useState<CertificationItemAnnotation[]>([]);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState('');
  const [saving, setSaving] = useState(false);
  const [downloadingNumber, setDownloadingNumber] = useState<number | null>(null);
  const { notifySuccess, notifyError } = useToastNotification();

  useEffect(() => {
    const controller = new AbortController();
    setLoading(true);
    setError('');

    certificationHierarchyRepository
      .fetchAnnotations(runId, itemId, controller.signal)
      .then(value => {
        if (!controller.signal.aborted) setAnnotations(value);
      })
      .catch(reason => {
        if (!controller.signal.aborted) {
          setError(reason instanceof Error ? reason.message : 'No se pudieron cargar los comentarios y evidencias.');
        }
      })
      .finally(() => {
        if (!controller.signal.aborted) setLoading(false);
      });

    return () => {
      controller.abort();
    };
  }, [itemId, runId]);

  async function handleSubmitComment(commentText: string, file: File | null) {
    if (!canAnnotate) return;
    if (!commentText && !file) {
      setError('Ingrese un comentario o seleccione un archivo de evidencia.');
      return;
    }

    setSaving(true);
    setError('');
    try {
      const created = await certificationHierarchyRepository.createAnnotation(
        runId,
        itemId,
        commentText,
        file,
      );
      setAnnotations(previous => [created, ...previous]);
      notifySuccess(
        created.hasAttachment
          ? 'Comentario y evidencia guardados correctamente.'
          : 'Comentario guardado correctamente.'
      );
    } catch (reason) {
      const msg = reason instanceof Error ? reason.message : 'No se pudo guardar la anotación.';
      setError(msg);
      notifyError(msg);
      throw reason;
    } finally {
      setSaving(false);
    }
  }

  async function downloadAttachment(annotation: CertificationItemAnnotation) {
    if (!annotation.hasAttachment) return;
    setDownloadingNumber(annotation.annotationNumber);
    setError('');
    try {
      const attachment = await certificationHierarchyRepository.downloadAttachment(
        runId,
        itemId,
        annotation.annotationNumber,
      );
      downloadBlobAttachment(attachment.blob, attachment.fileName || annotation.fileName);
    } catch (reason) {
      const msg = reason instanceof Error ? reason.message : 'No se pudo descargar la evidencia.';
      setError(msg);
      notifyError(msg);
    } finally {
      setDownloadingNumber(null);
    }
  }

  return (
    <div
      className="space-y-4 pt-1"
      aria-label={`Comentarios de ${access.accessDisplayName || access.accessCode}`}
    >
      {/* Header de Comentarios */}
      <div className="flex items-center justify-between gap-3 pb-1">
        <div className="flex items-center gap-2 min-w-0">
          <h3 className="text-sm font-semibold text-primary-color">
            Comentarios
          </h3>
          <span className="text-xs text-secondary-color">
            ({annotations.length})
          </span>
          <Pill size="xs" variant="slate">
            {comparisonLabel(access.accessComparisonResult)}
          </Pill>
          <span className="text-xs text-secondary-color truncate hidden sm:inline">
            · {access.accessDisplayName || access.accessCode}
          </span>
        </div>
        <Button
          type="button"
          variant="ghost"
          size="xs"
          className="h-7 w-7 p-0 text-secondary-color hover:text-primary-color shrink-0 rounded-md"
          onClick={onClose}
          title="Cerrar revisión"
        >
          <X className="size-4" />
        </Button>
      </div>

      {/* Detalle técnico colapsable */}
      <TechnicalResolutionDetail access={access} />

      {/* Historial de comentarios / actividad */}
      <div className="space-y-3">
        {loading ? (
          <div className="flex items-center justify-center py-6 text-xs text-secondary-color gap-2">
            <Loader2 className="size-4 animate-spin text-primary" />
            <span>Cargando actividad y evidencias...</span>
          </div>
        ) : annotations.length > 0 ? (
          annotations.map(annotation => (
            <div
              key={annotation.annotationNumber}
              className="rounded-xl border border-soft bg-card p-3.5 space-y-2 shadow-xs"
            >
              {/* Autor y fecha */}
              <div className="flex items-center justify-between gap-2">
                <div className="flex items-center gap-2 min-w-0">
                  <div className="w-5 h-5 rounded-full bg-[#855D28] text-white text-[10px] font-bold flex items-center justify-center shrink-0 select-none">
                    {getInitials(annotation.createdBy)}
                  </div>
                  <span className="font-semibold text-xs text-primary-color truncate">
                    {annotation.createdBy || 'Usuario'}
                  </span>
                  <span className="text-xs text-secondary-color shrink-0">
                    {formatRelativeOrAbsoluteDate(annotation.createdAt, ianaTimeZone)}
                  </span>
                </div>
              </div>

              {/* Comentario */}
              {annotation.comment && (
                <p className="text-xs text-primary-color whitespace-pre-wrap leading-relaxed pl-7">
                  {annotation.comment}
                </p>
              )}

              {/* Evidencia adjunta */}
              {annotation.hasAttachment && (
                <div className="pl-7 pt-0.5">
                  <div className="inline-flex items-center gap-2 px-2.5 py-1.5 rounded-lg border border-soft bg-muted/20 hover:bg-muted/40 transition-colors text-xs">
                    <Paperclip className="size-3.5 text-primary shrink-0" />
                    <span className="font-medium text-primary-color truncate max-w-[220px]">
                      {annotation.fileName}
                    </span>
                    <span className="text-[10px] text-secondary-color shrink-0">
                      ({formatFileSize(annotation.fileSize)})
                    </span>
                    <Button
                      type="button"
                      variant="ghost"
                      size="xs"
                      disabled={downloadingNumber === annotation.annotationNumber}
                      onClick={() => void downloadAttachment(annotation)}
                      className="h-6 px-1.5 text-secondary-color hover:text-primary-color ml-1 text-xs"
                      title="Descargar archivo de evidencia"
                    >
                      {downloadingNumber === annotation.annotationNumber ? (
                        <Loader2 className="size-3 animate-spin" />
                      ) : (
                        <Download className="size-3" />
                      )}
                    </Button>
                  </div>
                </div>
              )}
            </div>
          ))
        ) : (
          <div className="py-4 text-center text-xs text-placeholder-color">
            <MessageSquare className="size-5 text-placeholder-color mx-auto mb-1 opacity-50" />
            <p>Sin actividad registrada</p>
          </div>
        )}
      </div>

      {/* Input unificado de nuevo comentario / evidencia */}
      <div className="space-y-2">
        {canAnnotate && <CommentInput
          placeholder="Dejar un comentario..."
          onSubmit={handleSubmitComment}
          isSubmitting={saving}
          maxAttachmentBytes={maxEvidenceAttachmentBytes}
          onError={setError}
        />}

        {error && (
          <InlineCallout tone="danger" size="sm">
            {error}
          </InlineCallout>
        )}
      </div>
    </div>
  );
}
