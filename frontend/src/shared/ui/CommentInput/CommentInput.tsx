import { useState, useRef, type KeyboardEvent, type FormEvent } from 'react';
import { ArrowUp, Loader2, Paperclip, X } from 'lucide-react';
import { Button } from '@/components/ui/button';
import { Textarea } from '@/components/ui/textarea';
import { cn } from '@/lib/utils';
import { useUnsavedChangesGuard } from '@/shared/hooks/useUnsavedChangesGuard';

export interface CommentInputProps {
  /** Placeholder del área de texto */
  placeholder?: string;
  /** Función que se ejecuta al enviar el comentario y/o archivo adjunto */
  onSubmit: (comment: string, file: File | null) => Promise<void> | void;
  /** Estado de carga mientras se guarda */
  isSubmitting?: boolean;
  /** Si el input está completamente deshabilitado */
  disabled?: boolean;
  /** Si permite adjuntar archivos */
  allowAttachment?: boolean;
  /** Extensiones o tipos MIME aceptados para el archivo adjunto */
  attachmentAccept?: string;
  /** Tamaño máximo en bytes permitido para el archivo adjunto */
  maxAttachmentBytes?: number;
  /** Función para notificar error de validación (por ejemplo tamaño excedido) */
  onError?: (errorMessage: string) => void;
  /** Longitud máxima de caracteres en el textarea */
  maxLength?: number;
  /** Altura mínima en px del textarea */
  minHeight?: number;
  /** Clases CSS adicionales para el contenedor principal */
  className?: string;
}

function formatFileSize(value: number) {
  if (value < 1024) return `${value} B`;
  if (value < 1024 * 1024) return `${(value / 1024).toLocaleString('es-AR', { maximumFractionDigits: 1 })} KB`;
  return `${(value / (1024 * 1024)).toLocaleString('es-AR', { maximumFractionDigits: 1 })} MB`;
}

/**
 * Componente CommentInput estilo Linear / SATAxis:
 * - Textarea canónico de la aplicación, incluido su borde y foco accesible.
 * - Acciones integradas visualmente sin redefinir el estado de foco del campo.
 * - Soporte de envío rápido (Ctrl+Enter / Cmd+Enter).
 * - Selector de archivo integrado con vista previa compacta del archivo adjunto.
 * - Botones sutiles de clip (adjuntar) y flecha arriba (enviar/guardar).
 */
export function CommentInput({
  placeholder = 'Dejar un comentario...',
  onSubmit,
  isSubmitting = false,
  disabled = false,
  allowAttachment = true,
  attachmentAccept = '.csv,.docx,.eml,.jpeg,.jpg,.json,.log,.msg,.pdf,.png,.txt,.xlsx,.xml,.zip',
  maxAttachmentBytes = 50 * 1024 * 1024,
  onError,
  maxLength = 4000,
  minHeight = 48,
  className,
}: CommentInputProps) {
  const [comment, setComment] = useState('');
  const [attachedFile, setAttachedFile] = useState<File | null>(null);
  const [fileInputKey, setFileInputKey] = useState(0);
  const guard = useUnsavedChangesGuard(comment.length > 0 || attachedFile !== null, isSubmitting, {
    registerBeforeClose: false, blockSearchChanges: true, blockStateChanges: true,
  });

  const fileInputRef = useRef<HTMLInputElement>(null);
  const textareaRef = useRef<HTMLTextAreaElement>(null);

  const canSubmit = !disabled && !isSubmitting && (Boolean(comment.trim()) || Boolean(attachedFile));

  async function handleSend() {
    if (!canSubmit) return;

    if (attachedFile && maxAttachmentBytes && attachedFile.size > maxAttachmentBytes) {
      onError?.(`El archivo adjunto supera el máximo permitido de ${formatFileSize(maxAttachmentBytes)}.`);
      return;
    }

    try {
      await onSubmit(comment.trim(), attachedFile);
      guard.markSaved();
      setComment('');
      setAttachedFile(null);
      setFileInputKey(prev => prev + 1);
    } catch {
      // El error es manejado en el onSubmit externo
    }
  }

  function handleFormSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    void handleSend();
  }

  function handleKeyDown(event: KeyboardEvent<HTMLTextAreaElement>) {
    if ((event.ctrlKey || event.metaKey) && event.key === 'Enter') {
      event.preventDefault();
      void handleSend();
    }
  }

  function handleFileSelected(file: File | null) {
    if (file && maxAttachmentBytes && file.size > maxAttachmentBytes) {
      onError?.(`El archivo adjunto supera el máximo permitido de ${formatFileSize(maxAttachmentBytes)}.`);
      return;
    }
    setAttachedFile(file);
  }

  return (
    <form onSubmit={handleFormSubmit} className={cn('w-full', className)}>
      <div className="relative w-full">
        <Textarea
          ref={textareaRef}
          value={comment}
          disabled={disabled || isSubmitting}
          maxLength={maxLength}
          rows={2}
          placeholder={placeholder}
          onChange={e => setComment(e.target.value)}
          onKeyDown={handleKeyDown}
          style={{ height: `${Math.max(minHeight + 64 + (attachedFile ? 36 : 0), 112)}px` }}
          className={cn(
            'resize-none text-xs leading-relaxed',
            attachedFile ? '!pb-[4.75rem]' : '!pb-12',
          )}
        />

        {/* Chip de archivo adjunto seleccionado, dentro del área del campo. */}
        {attachedFile && (
          <div className="pointer-events-none absolute inset-x-3 bottom-11 flex items-center gap-1.5">
            <div className="inline-flex items-center gap-1.5 px-2.5 py-1 rounded-md bg-muted/40 border border-soft text-xs text-primary-color animate-in fade-in duration-150">
              <Paperclip className="size-3 text-primary shrink-0" />
              <span className="font-medium truncate max-w-[220px]">{attachedFile.name}</span>
              <span className="text-[10px] text-secondary-color shrink-0">({formatFileSize(attachedFile.size)})</span>
              <button
                type="button"
                disabled={disabled || isSubmitting}
                onClick={() => setAttachedFile(null)}
                className="pointer-events-auto text-secondary-color hover:text-rose-500 cursor-pointer ml-1 p-0.5 rounded transition-colors"
                title="Quitar archivo"
                aria-label="Quitar archivo adjunto"
              >
                <X className="size-3" />
              </button>
            </div>
          </div>
        )}

        {/* Barra inferior superpuesta, sin reemplazar el borde/foco del Textarea. */}
        <div className="pointer-events-none absolute inset-x-3 bottom-2 flex items-center justify-between">
          {allowAttachment && (
            <input
              ref={fileInputRef}
              key={fileInputKey}
              type="file"
              className="hidden"
              accept={attachmentAccept}
              disabled={disabled || isSubmitting}
              onChange={e => handleFileSelected(e.target.files?.[0] ?? null)}
            />
          )}

          <span className="text-[10px] text-secondary-color select-none">
            {attachedFile ? '' : maxAttachmentBytes ? `Máx. ${formatFileSize(maxAttachmentBytes)}` : ''}
          </span>

          <div className="flex items-center gap-1.5 ml-auto">
            {allowAttachment && (
              <Button
                type="button"
                variant="ghost"
                size="xs"
                disabled={disabled || isSubmitting}
                className="pointer-events-auto h-7 w-7 p-0 text-secondary-color hover:text-primary-color rounded-md"
                onClick={() => fileInputRef.current?.click()}
                title="Adjuntar evidencia"
                aria-label="Adjuntar archivo"
              >
                <Paperclip className="size-4" />
              </Button>
            )}

            <Button
              type="submit"
              size="xs"
              disabled={!canSubmit}
              className="pointer-events-auto h-7 w-7 p-0 rounded-md bg-primary text-primary-foreground hover:bg-primary/90 disabled:opacity-40 transition-opacity"
              title="Guardar comentario (Ctrl+Enter)"
              aria-label="Guardar"
            >
              {isSubmitting ? (
                <Loader2 className="size-3.5 animate-spin" />
              ) : (
                <ArrowUp className="size-4" />
              )}
            </Button>
          </div>
        </div>
      </div>
    </form>
  );
}
