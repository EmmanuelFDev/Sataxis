import * as React from "react";
import { toast } from "sonner";
import { Check, Info, AlertCircle, AlertTriangle, X, Maximize2, Copy, Loader2 } from "lucide-react";
import { sataxisAlert } from "@/features/dialogs/SataxisDialogs";
import ActionMenuPopover from "@/components/ui/ActionMenuPopover";
import Button from "@/components/ui/AxisButton/Button";
import { getApiErrorDisplayMessage } from "@/services/api";

export function formatBackendErrorMessage(msg: string): {
  summary: string;
  formattedDetail: string;
  hasDetails: boolean;
} {
  if (!msg) return { summary: '', formattedDetail: '', hasDetails: false };

  // Si contiene separadores " | " típicos del backend
  if (msg.includes(' | ')) {
    const parts = msg.split(' | ');
    const summary = parts[0]?.trim() || msg;
    const details = parts.slice(1).join('\n');
    const formattedDetail = `${summary}\n\n${details}`;
    return {
      summary,
      formattedDetail,
      hasDetails: true,
    };
  }

  // Si contiene saltos de línea
  if (msg.includes('\n')) {
    const lines = msg.split('\n');
    const summary = lines.map((line) => line.trimEnd()).join('\n').trim() || msg;
    return {
      summary,
      formattedDetail: msg,
      hasDetails: true,
    };
  }

  // Si es un mensaje muy largo (> 110 caracteres)
  if (msg.length > 110) {
    return {
      summary: msg.slice(0, 105) + '...',
      formattedDetail: msg,
      hasDetails: true,
    };
  }

  return {
    summary: msg,
    formattedDetail: msg,
    hasDetails: true,
  };
}

export const NOTIFICATION_DIALOG_THRESHOLD = 150;

/**
 * Determina si un mensaje de notificación excede la longitud aceptable para un toast
 * o si contiene demasiadas líneas (> 2), requiriendo apertura automática en diálogo modal.
 */
export function isLongNotification(message?: string | null, subtitle?: string | null): boolean {
  const m = (message ?? '').trim();
  const s = (subtitle ?? '').trim();
  if (!m && !s) return false;

  const totalLength = m.length + (s ? s.length + 1 : 0);
  if (totalLength > NOTIFICATION_DIALOG_THRESHOLD) return true;

  // Un único salto de línea (2 líneas breves) es admisible en un toast.
  // Se considera largo si tiene más de 2 líneas (3 o más) o saltos de párrafo.
  const mLines = m ? m.split('\n').length : 0;
  const sLines = s ? s.split('\n').length : 0;
  if (mLines > 2 || sLines > 2) return true;

  return false;
}

export async function copyTextToClipboard(text: string): Promise<boolean> {
  try {
    if (navigator?.clipboard?.writeText) {
      await navigator.clipboard.writeText(text);
      return true;
    }
  } catch { }

  const activeElement = document.activeElement;
  const textArea = document.createElement("textarea");
  try {
    textArea.value = text;
    textArea.style.position = "fixed";
    textArea.style.left = "-999999px";
    textArea.style.top = "-999999px";
    textArea.style.opacity = "0";
    document.body.appendChild(textArea);
    textArea.focus();
    textArea.select();
    return document.execCommand("copy");
  } catch {
    return false;
  } finally {
    textArea.remove();
    if (activeElement instanceof HTMLElement) activeElement.focus();
  }
}

function showCopySuccessToast(message: string, duration = 2500) {
  const toastId = Math.random().toString(36).substring(2, 9);
  toast.custom(
    () => (
      <ToastCard
        icon={<Copy className="h-4 w-4 text-blue-600 shrink-0" />}
        title={message}
        onDismiss={() => toast.dismiss(toastId)}
      />
    ),
    { id: toastId, duration }
  );
}

export interface ToastAction {
  label: string;
  onClick: () => void;
}

export interface ToastPresentationOptions {
  presentation?: 'auto' | 'toast';
}

interface ToastCardProps {
  icon: React.ReactNode;
  title: string;
  subtitle?: React.ReactNode;
  subtitleIcon?: React.ReactNode;
  secondarySubtitle?: React.ReactNode;
  hasDetails?: boolean;
  formattedDetail?: string;
  action?: ToastAction;
  actionVariant?: 'button' | 'link';
  presentation?: ToastPresentationOptions['presentation'];
  onDismiss: () => void;
}

function ToastCard({
  icon,
  title,
  subtitle,
  subtitleIcon,
  secondarySubtitle,
  formattedDetail,
  action,
  actionVariant = 'button',
  presentation = 'auto',
  onDismiss,
}: ToastCardProps) {
  const [offsetX, setOffsetX] = React.useState(0);
  const [isDragging, setIsDragging] = React.useState(false);
  const startXRef = React.useRef<number | null>(null);
  const currentXRef = React.useRef(0);
  const alertedRef = React.useRef(false);

  React.useEffect(() => {
    if (
      presentation !== 'toast' &&
      !alertedRef.current &&
      (isLongNotification(formattedDetail) || isLongNotification(title))
    ) {
      alertedRef.current = true;
      onDismiss();
      void sataxisAlert(formattedDetail || title, {
        title: formattedDetail ? title : "Información",
        confirmLabel: "Entendido",
        tone: formattedDetail ? "danger" : "primary",
      });
    }
  }, [formattedDetail, title, presentation, onDismiss]);

  const handlePointerDown = (e: React.PointerEvent) => {
    if (e.button !== 0) return;
    const target = e.target as HTMLElement;
    if (
      target.closest("button") ||
      target.closest("a") ||
      target.closest('[role="menu"]') ||
      target.closest('[role="option"]') ||
      target.closest(".action-menu-popover")
    ) {
      return;
    }
    startXRef.current = e.clientX;
    currentXRef.current = 0;
    setIsDragging(true);
    (e.currentTarget as HTMLElement).setPointerCapture(e.pointerId);
  };

  const handlePointerMove = (e: React.PointerEvent) => {
    if (startXRef.current === null) return;
    const diff = e.clientX - startXRef.current;
    const clamped = diff > 0 ? diff : diff * 0.2;
    currentXRef.current = clamped;
    setOffsetX(clamped);
  };

  const handlePointerUp = (e: React.PointerEvent) => {
    if (startXRef.current === null) return;
    const finalDiff = currentXRef.current;
    startXRef.current = null;
    setIsDragging(false);

    try {
      (e.currentTarget as HTMLElement).releasePointerCapture(e.pointerId);
    } catch { }

    if (finalDiff > 65) {
      setOffsetX(400);
      setTimeout(() => {
        onDismiss();
      }, 150);
    } else {
      setOffsetX(0);
    }
  };

  return (
    <div
      onPointerDown={handlePointerDown}
      onPointerMove={handlePointerMove}
      onPointerUp={handlePointerUp}
      onPointerCancel={handlePointerUp}
      style={{
        transform: `translateX(${offsetX}px)`,
        opacity: offsetX > 0 ? Math.max(0.1, 1 - offsetX / 280) : 1,
        transition: isDragging
          ? "none"
          : "transform 0.25s cubic-bezier(0.16, 1, 0.3, 1), opacity 0.25s ease",
        touchAction: "none",
      }}
      className={`flex items-start gap-3 w-[420px] max-w-[calc(100vw-32px)] p-3.5 bg-white border border-slate-200 shadow-xl rounded-xl text-slate-900 pointer-events-auto select-none ${isDragging ? "cursor-grabbing" : "cursor-grab"
        }`}
    >
      <div className="shrink-0 flex items-center justify-center pt-0.5 pointer-events-none">
        {icon}
      </div>
      <div className="flex-1 min-w-0 flex flex-col">
        <div className="flex items-start justify-between gap-2 w-full min-h-[22px]">
          <span className="font-semibold text-primary-color text-sm leading-snug break-words pointer-events-none line-clamp-3">
            {title}
          </span>
          <div className="inline-flex items-center gap-1 shrink-0 pointer-events-auto">
            {formattedDetail && (
              <ActionMenuPopover
                placement="top-right"
                items={[
                  {
                    icon: <Maximize2 className="w-3.5 h-3.5 text-inherit" />,
                    label: "Ver detalle",
                    onClick: () => {
                      void sataxisAlert(formattedDetail, {
                        title,
                        confirmLabel: "Entendido",
                        tone: "danger",
                      });
                    },
                  },
                  {
                    icon: <Copy className="w-3.5 h-3.5 text-inherit" />,
                    label: "Copiar",
                    onClick: () => {
                      void copyTextToClipboard(formattedDetail).then((success) => {
                        if (success) {
                          showCopySuccessToast("Detalle del error copiado al portapapeles");
                        }
                      });
                    },
                  },
                ]}
              />
            )}
            <Button
              type="button"
              variant="ghost"
              size="sm"
              title="Cerrar notificación"
              className="h-6 w-6 p-0 flex items-center justify-center shrink-0 cursor-pointer"
              onPointerDown={(e: React.PointerEvent) => {
                e.preventDefault();
                e.stopPropagation();
              }}
              onMouseDown={(e: React.MouseEvent) => {
                e.preventDefault();
                e.stopPropagation();
              }}
              onClick={(e: React.MouseEvent) => {
                e.preventDefault();
                e.stopPropagation();
                onDismiss();
              }}
            >
              <X size={13} />
            </Button>
          </div>
        </div>
        {subtitle && (
          <div className="flex items-center gap-1.5 min-w-0 text-xs text-slate-600 leading-relaxed m-0 mt-1 pointer-events-none">
            {subtitleIcon && <span className="shrink-0 text-slate-400 flex items-center">{subtitleIcon}</span>}
            <span className="min-w-0 break-words whitespace-pre-line line-clamp-3">{subtitle}</span>
          </div>
        )}
        {secondarySubtitle && (
          <div className="text-[11.5px] text-slate-500 leading-snug m-0 mt-1 pointer-events-none break-words line-clamp-2">
            {secondarySubtitle}
          </div>
        )}
        {action && (
          <div className="mt-2 pointer-events-auto">
            {actionVariant === 'link' ? (
              <button
                type="button"
                className="inline-flex items-center text-xs font-medium text-blue-600 transition-colors hover:text-blue-700 hover:underline cursor-pointer border-none bg-transparent p-0 text-left"
                onPointerDown={(event: React.PointerEvent) => event.stopPropagation()}
                onClick={(event: React.MouseEvent) => {
                  event.preventDefault();
                  event.stopPropagation();
                  action.onClick();
                }}
              >
                {action.label}
              </button>
            ) : (
              <Button
                type="button"
                variant="ghost"
                size="sm"
                className="h-7 px-2 text-xs"
                onPointerDown={(event: React.PointerEvent) => event.stopPropagation()}
                onClick={(event: React.MouseEvent) => {
                  event.preventDefault();
                  event.stopPropagation();
                  action.onClick();
                }}
              >
                {action.label}
              </Button>
            )}
          </div>
        )}
      </div>
    </div>
  );
}

export function notifySuccess(message: string, duration = 4000, id?: string, action?: ToastAction, options?: ToastPresentationOptions) {
  const presentation = options?.presentation ?? 'toast';
  if (presentation !== 'toast' && isLongNotification(message)) {
    void sataxisAlert(message, {
      title: "Operación completada",
      confirmLabel: "Entendido",
      tone: "primary",
    });
    return;
  }

  const toastId = id || Math.random().toString(36).substring(2, 9);
  return toast.custom(
    () => (
      <ToastCard
        icon={<Check className="h-4 w-4 text-emerald-600 shrink-0" />}
        title={message}
        action={action}
        presentation={presentation}
        onDismiss={() => toast.dismiss(toastId)}
      />
    ),
    { id: toastId, duration }
  );
}

export function notifyError(
  message: unknown,
  title?: string,
  duration = 6000,
  id?: string,
  options?: ToastPresentationOptions,
  action?: ToastAction,
) {
  const rawMsg =
    message instanceof Error
      ? message.message
      : typeof message === "string"
        ? message
        : JSON.stringify(message);

  const headerTitle = title || "Error al procesar la solicitud";
  const { summary, formattedDetail, hasDetails } = formatBackendErrorMessage(rawMsg);
  const detailToTest = formattedDetail || rawMsg;

  if (
    options?.presentation !== 'toast'
    && (isLongNotification(detailToTest) || isLongNotification(headerTitle, summary))
  ) {
    void sataxisAlert(detailToTest, {
      title: headerTitle,
      confirmLabel: "Entendido",
      tone: "danger",
    });
    return;
  }

  const toastId = id || Math.random().toString(36).substring(2, 9);
  return toast.custom(
    () => (
      <ToastCard
        icon={<AlertCircle className="h-4 w-4 text-rose-600 shrink-0" />}
        title={headerTitle}
        subtitle={summary || (rawMsg !== headerTitle ? rawMsg : undefined)}
        hasDetails={hasDetails}
        formattedDetail={formattedDetail}
        presentation={options?.presentation}
        action={action}
        onDismiss={() => toast.dismiss(toastId)}
      />
    ),
    { id: toastId, duration }
  );
}

export function notifyWarning(message: string, subtitle = "", duration = 5000, id?: string, action?: ToastAction) {
  if (isLongNotification(message, subtitle)) {
    const fullMessage = subtitle ? `${message}\n\n${subtitle}` : message;
    void sataxisAlert(fullMessage, {
      title: "Advertencia",
      confirmLabel: "Entendido",
      tone: "primary",
    });
    return;
  }

  const toastId = id || Math.random().toString(36).substring(2, 9);
  return toast.custom(
    () => (
      <ToastCard
        icon={<Info className="h-4 w-4 text-amber-500 shrink-0" />}
        title={message}
        subtitle={subtitle || undefined}
        action={action}
        onDismiss={() => toast.dismiss(toastId)}
      />
    ),
    { id: toastId, duration }
  );
}

export function notifyInformation(message: string, subtitle = "", duration = 5000, id?: string, action?: ToastAction) {
  if (isLongNotification(message, subtitle)) {
    const fullMessage = subtitle ? `${message}\n\n${subtitle}` : message;
    void sataxisAlert(fullMessage, {
      title: "Información",
      confirmLabel: "Entendido",
      tone: "primary",
    });
    return;
  }

  const toastId = id || Math.random().toString(36).substring(2, 9);
  return toast.custom(
    () => (
      <ToastCard
        icon={<Info className="h-4 w-4 text-blue-500 shrink-0" />}
        title={message}
        subtitle={subtitle || undefined}
        action={action}
        onDismiss={() => toast.dismiss(toastId)}
      />
    ),
    { id: toastId, duration }
  );
}

export function notifyLoading(message: string, duration = 2000, id?: string, action?: ToastAction) {
  const toastId = id || Math.random().toString(36).substring(2, 9);
  return toast.custom(
    () => (
      <ToastCard
        icon={<Loader2 className="h-4 w-4 text-slate-500 animate-spin shrink-0" />}
        title={message}
        action={action}
        presentation="toast"
        onDismiss={() => toast.dismiss(toastId)}
      />
    ),
    { id: toastId, duration }
  );
}

export interface OperationToastInput {
  id: string;
  tone: 'loading' | 'success' | 'info' | 'warning' | 'error';
  title: string;
  subtitle?: React.ReactNode;
  secondarySubtitle?: React.ReactNode;
  itemIcon?: React.ReactNode;
  action?: ToastAction;
  duration?: number;
  onUserDismiss?: () => void;
}

function OperationToastIcon({ tone }: { tone: OperationToastInput['tone'] }) {
  switch (tone) {
    case 'loading':
      return <Loader2 className="h-4 w-4 text-slate-500 animate-spin shrink-0" aria-hidden="true" />;
    case 'success':
      return (
        <span
          className="inline-flex h-4 w-4 items-center justify-center rounded-full bg-emerald-600 text-white shrink-0"
          aria-hidden="true"
        >
          <Check className="h-2.5 w-2.5 stroke-[3]" />
        </span>
      );
    case 'info':
      return <Info className="h-4 w-4 text-blue-500 shrink-0" aria-hidden="true" />;
    case 'warning':
      return <AlertTriangle className="h-4 w-4 text-amber-500 shrink-0" aria-hidden="true" />;
    case 'error':
      return <AlertCircle className="h-4 w-4 text-rose-600 shrink-0" aria-hidden="true" />;
  }
}

export function showOperationToast(input: OperationToastInput) {
  return toast.custom(
    () => (
      <ToastCard
        icon={<OperationToastIcon tone={input.tone} />}
        title={input.title}
        subtitle={input.subtitle}
        subtitleIcon={input.itemIcon}
        secondarySubtitle={input.secondarySubtitle}
        action={input.action}
        actionVariant="link"
        presentation="toast"
        onDismiss={() => {
          input.onUserDismiss?.();
          toast.dismiss(input.id);
        }}
      />
    ),
    {
      id: input.id,
      duration: input.duration ?? (input.tone === 'loading' ? Infinity : 6500),
    },
  );
}

export function dismissNotification(id?: string | number) {
  toast.dismiss(id);
}

export function useToastNotification() {

  async function notifyPromise<T = any>(
    promise: Promise<T>,
    messages: {
      loading: string;
      success: string | ((result: T) => string);
      errorMessage?: string;
    },
    options?: {
      onSuccess?: (result: T) => void;
      title?: string;
      onCancel?: () => void;
      onErrorCallback?: (err: any) => void;
      duration?: number;
      isInformational?: (result: T) => boolean;
      presentation?: ToastPresentationOptions['presentation'];
    }
  ): Promise<T | false> {
    const toastId = Math.random().toString(36).substring(2, 9);
    toast.custom(
      () => (
        <ToastCard
          icon={<Loader2 className="h-4 w-4 text-slate-500 animate-spin shrink-0" />}
          title={messages.loading}
          presentation={options?.presentation ?? 'toast'}
          onDismiss={() => {
            try {
              options?.onCancel?.();
            } catch { }
            toast.dismiss(toastId);
          }}
        />
      ),
      { id: toastId }
    );

    try {
      const result = await promise;
      toast.dismiss(toastId);

      const successMsg =
        typeof messages.success === "function"
          ? messages.success(result)
          : messages.success;

      const resObj = typeof result === "object" && result !== null ? (result as any) : null;
      const resMsg = String(resObj?.message ?? "").toLowerCase();
      const hasNeedsAttention =
        resObj?.reconciliation?.outcome === "NeedsAttention" ||
        (resObj?.reconciliation?.missingRecipients ?? 0) > 0 ||
        (resObj?.reconciliation?.issues?.length ?? 0) > 0 ||
        resMsg.includes("necesita atención") ||
        resMsg.includes("ya estaba vigente") ||
        resMsg.includes("ya se encuentra");

      const isInformational = options?.isInformational?.(result) ?? hasNeedsAttention;
      const successPresentation = options?.presentation ?? 'toast';

      if (successPresentation !== 'toast' && isLongNotification(successMsg)) {
        const alertTitle =
          options?.title ??
          (isInformational
            ? (hasNeedsAttention ? "Atención" : "Información")
            : "Operación completada");
        void sataxisAlert(successMsg, {
          title: alertTitle,
          confirmLabel: "Entendido",
          tone: "primary",
        });
      } else {
        const successToastId = Math.random().toString(36).substring(2, 9);
        toast.custom(
          () => (
            <ToastCard
              icon={
                isInformational ? (
                  <Info className="h-4 w-4 text-blue-500 shrink-0" />
                ) : (
                  <Check className="h-4 w-4 text-emerald-600 shrink-0" />
                )
              }
              title={successMsg}
              presentation={successPresentation}
              onDismiss={() => toast.dismiss(successToastId)}
            />
          ),
          { id: successToastId, duration: options?.duration ?? (isInformational ? 4500 : 3500) }
        );
      }

      options?.onSuccess?.(result);
      return result;
    } catch (err: any) {
      toast.dismiss(toastId);

      if (err?.name === "AbortError") {
        return false;
      }

      const errorMsg = getApiErrorDisplayMessage(err);

      const headerMessage = messages.errorMessage || "Error al procesar la solicitud";
      const fullHeader = options?.title ? `${options.title}: ${headerMessage}` : headerMessage;
      const { summary, formattedDetail, hasDetails } = formatBackendErrorMessage(errorMsg);
      const detailToTest = formattedDetail || errorMsg;

      if (
        options?.presentation !== 'toast'
        && (isLongNotification(detailToTest) || isLongNotification(fullHeader, summary))
      ) {
        void sataxisAlert(detailToTest, {
          title: fullHeader,
          confirmLabel: "Entendido",
          tone: "danger",
        });
      } else {
        const errorToastId = Math.random().toString(36).substring(2, 9);
        toast.custom(
          () => (
            <ToastCard
              icon={<AlertCircle className="h-4 w-4 text-rose-600 shrink-0" />}
              title={fullHeader}
              subtitle={summary || (errorMsg !== headerMessage ? errorMsg : undefined)}
              hasDetails={hasDetails}
              formattedDetail={formattedDetail}
              presentation={options?.presentation}
              onDismiss={() => toast.dismiss(errorToastId)}
            />
          ),
          { id: errorToastId, duration: 7000 }
        );
      }

      options?.onErrorCallback?.(err);
      throw err;
    }
  }

  return {
    notifySuccess,
    notifyError,
    notifyWarning,
    notifyInformation,
    notifyLoading,
    notifyPromise,
    dismissNotification,
  };
}

export default useToastNotification;
