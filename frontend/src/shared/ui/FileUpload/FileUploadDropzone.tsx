import { cn } from '@/lib/utils';
import { AlertCircle, CheckCircle2, File, FileText, Image as ImageIcon, UploadCloud, X } from 'lucide-react';
import React, { useCallback, useRef, useState } from 'react';

export interface UploadedFileItem {
  id: string;
  file: File;
  name: string;
  sizeFormatted: string;
  progress?: number;
  status: 'pending' | 'uploading' | 'success' | 'error';
  errorMessage?: string;
}

export interface FileUploadDropzoneProps {
  /** Callback cuando se agregan archivos */
  onFilesSelected?: (files: File[]) => void;
  /** Callback para eliminar un archivo */
  onFileRemoved?: (fileId: string) => void;
  /** Tipos MIME o extensiones permitidas (ej. ".json,.csv,.pdf,image/*") */
  accept?: string;
  /** Permitir selección múltiple */
  multiple?: boolean;
  /** Tamaño máximo por archivo en Bytes (por defecto 10MB) */
  maxSizeBytes?: number;
  /** Deshabilitar la zona de carga */
  disabled?: boolean;
  /** Título principal */
  title?: string;
  /** Subtítulo descriptivo */
  description?: string;
  /** Clases CSS adicionales */
  className?: string;
}

function formatBytes(bytes: number, decimals = 1): string {
  if (bytes === 0) return '0 Bytes';
  const k = 1024;
  const dm = decimals < 0 ? 0 : decimals;
  const sizes = ['Bytes', 'KB', 'MB', 'GB'];
  const i = Math.floor(Math.log(bytes) / Math.log(k));
  return parseFloat((bytes / Math.pow(k, i)).toFixed(dm)) + ' ' + sizes[i];
}

function getFileIcon(fileName: string) {
  const ext = fileName.split('.').pop()?.toLowerCase();
  if (['png', 'jpg', 'jpeg', 'svg', 'webp'].includes(ext || '')) {
    return <ImageIcon className="size-4 text-sky-500" />;
  }
  if (['json', 'js', 'ts', 'tsx'].includes(ext || '')) {
    return <FileText className="size-4 text-amber-500" />;
  }
  return <File className="size-4 text-secondary-color" />;
}

/**
 * Componente FileUploadDropzone empresarial con soporte Drag & Drop,
 * previsualización de archivos, validación de tamaños y lista interactiva.
 */
export function FileUploadDropzone({
  onFilesSelected,
  onFileRemoved,
  accept,
  multiple = true,
  maxSizeBytes = 10 * 1024 * 1024, // 10MB
  disabled = false,
  title = 'Subir archivos',
  description = 'Arrastrá y soltá tus archivos aquí, o hacé clic para examinar',
  className,
}: FileUploadDropzoneProps) {
  const [isDragOver, setIsDragOver] = useState(false);
  const [fileList, setFileList] = useState<UploadedFileItem[]>([]);
  const inputRef = useRef<HTMLInputElement>(null);

  const processFiles = useCallback(
    (rawFiles: FileList | File[]) => {
      const newItems: UploadedFileItem[] = [];
      const acceptedFiles: File[] = [];

      Array.from(rawFiles).forEach((file) => {
        const id = `${file.name}-${Date.now()}-${Math.random().toString(36).substring(2, 7)}`;
        const isTooLarge = file.size > maxSizeBytes;

        const item: UploadedFileItem = {
          id,
          file,
          name: file.name,
          sizeFormatted: formatBytes(file.size),
          status: isTooLarge ? 'error' : 'success',
          errorMessage: isTooLarge ? `Supera el límite de ${formatBytes(maxSizeBytes)}` : undefined,
        };

        newItems.push(item);
        if (!isTooLarge) {
          acceptedFiles.push(file);
        }
      });

      setFileList((prev) => (multiple ? [...prev, ...newItems] : newItems));
      if (acceptedFiles.length > 0) {
        onFilesSelected?.(acceptedFiles);
      }
    },
    [maxSizeBytes, multiple, onFilesSelected]
  );

  const handleDragOver = (e: React.DragEvent) => {
    e.preventDefault();
    if (disabled) return;
    setIsDragOver(true);
  };

  const handleDragLeave = (e: React.DragEvent) => {
    e.preventDefault();
    setIsDragOver(false);
  };

  const handleDrop = (e: React.DragEvent) => {
    e.preventDefault();
    setIsDragOver(false);
    if (disabled) return;
    if (e.dataTransfer.files && e.dataTransfer.files.length > 0) {
      processFiles(e.dataTransfer.files);
    }
  };

  const handleInputChange = (e: React.ChangeEvent<HTMLInputElement>) => {
    if (e.target.files && e.target.files.length > 0) {
      processFiles(e.target.files);
      e.target.value = ''; // Reset
    }
  };

  const handleRemove = (fileId: string) => {
    setFileList((prev) => prev.filter((item) => item.id !== fileId));
    onFileRemoved?.(fileId);
  };

  return (
    <div className={cn('flex flex-col gap-3 w-full', className)}>
      {/* Zona Drag & Drop */}
      <div
        onClick={() => !disabled && inputRef.current?.click()}
        onDragOver={handleDragOver}
        onDragLeave={handleDragLeave}
        onDrop={handleDrop}
        className={cn(
          'relative flex flex-col items-center justify-center p-6 border-2 border-dashed rounded-xl transition-all select-none cursor-pointer',
          isDragOver
            ? 'border-zinc-900 bg-zinc-50 dark:border-zinc-100 /60 scale-[0.99]'
            : 'border-zinc-300 dark:border-zinc-700 bg-zinc-50/50 /40 hover:bg-zinc-100/50 dark:hover:bg-zinc-800/40 hover:border-zinc-400',
          disabled && 'opacity-50 cursor-not-allowed hover:border-zinc-300 hover:bg-zinc-50/50'
        )}
      >
        <input
          ref={inputRef}
          type="file"
          accept={accept}
          multiple={multiple}
          disabled={disabled}
          onChange={handleInputChange}
          className="hidden"
        />

        <div className="size-10 rounded-full bg-white  border border-soft flex items-center justify-center shadow-sm mb-3">
          <UploadCloud className={cn('size-5 text-secondary-color transition-transform', isDragOver && 'scale-110 text-primary-color')} />
        </div>

        <h4 className="text-xs font-semibold text-primary-color leading-tight mb-1">{title}</h4>
        <p className="text-[11px] text-secondary-color text-center max-w-sm leading-relaxed mb-2">{description}</p>

        {accept && (
          <span className="text-[10px] text-secondary-color uppercase tracking-wider font-mono">
            Formatos permitidos: {accept.replace(/\./g, ' ')}
          </span>
        )}
      </div>

      {/* Lista de archivos cargados */}
      {fileList.length > 0 && (
        <div className="flex flex-col gap-1.5">
          <div className="flex items-center justify-between text-xs font-semibold text-secondary-color px-1">
            <span>Archivos seleccionados ({fileList.length})</span>
            <button
              type="button"
              onClick={() => setFileList([])}
              className="text-[11px] text-secondary-color hover:text-red-600 hover:underline border-none bg-transparent cursor-pointer p-0"
            >
              Limpiar todos
            </button>
          </div>

          <div className="flex flex-col gap-1 max-h-48 overflow-y-auto sataxis-custom-scrollbar p-0.5">
            {fileList.map((item) => (
              <div
                key={item.id}
                className={cn(
                  'flex items-center justify-between gap-2 px-3 py-2 rounded-lg border bg-white  text-xs shadow-sm transition-all',
                  item.status === 'error' ? 'border-red-300 dark:border-red-900 bg-red-50/30' : 'border-soft'
                )}
              >
                <div className="flex items-center gap-2.5 min-w-0 flex-1">
                  <div className="shrink-0">{getFileIcon(item.name)}</div>
                  <div className="flex flex-col min-w-0 truncate">
                    <span className="text-xs font-medium text-primary-color truncate leading-tight">{item.name}</span>
                    <span className="text-[10px] text-secondary-color leading-tight">
                      {item.sizeFormatted} {item.errorMessage && `· ${item.errorMessage}`}
                    </span>
                  </div>
                </div>

                <div className="flex items-center gap-2 shrink-0">
                  {item.status === 'success' && (
                    <CheckCircle2 className="size-4 text-emerald-500 shrink-0" />
                  )}
                  {item.status === 'error' && (
                    <AlertCircle className="size-4 text-red-500 shrink-0" />
                  )}

                  <button
                    type="button"
                    onClick={() => handleRemove(item.id)}
                    className="p-1 rounded text-secondary-color hover:text-primary-color hover:bg-zinc-100 dark:hover:bg-zinc-800 transition-colors border-none bg-transparent cursor-pointer"
                  >
                    <X className="size-3.5" />
                  </button>
                </div>
              </div>
            ))}
          </div>
        </div>
      )}
    </div>
  );
}
