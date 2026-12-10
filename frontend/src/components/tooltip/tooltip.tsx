// components/UiTooltip.tsx
import { cn } from "@/lib/utils";
import { Popover, Tooltip } from "@base-ui/react";
import { FC, ReactNode, RefObject, useCallback, useEffect, useRef, useState } from "react";
import {
    UiTooltipPopoverCard,
    UiTooltipTriggerBadge,
    type UiTooltipPage,
} from "./UiTooltipPopoverCard";

export { UiTooltipTriggerBadge, type UiTooltipPage };

interface UiTooltipProps {
    text?: ReactNode;
    pages?: readonly UiTooltipPage[];
    initialPage?: number;
    children: ReactNode;
    sideOffset?: number;
    glowColor?: string;
    triggerClassName?: string;
    triggerElement?: 'div' | 'span';
    className?: string;
    delay?: number;
    disabled?: boolean;
    openOnFocus?: boolean;
    suppressAfterClick?: boolean;
    followCursor?: boolean;
    interactive?: boolean;
    closeOnScroll?: boolean;
    side?: 'bottom' | 'top' | 'left' | 'right';
    align?: 'start' | 'center' | 'end';
    variant?: 'light' | 'dark' | 'auto' | 'themed' | 'contrast' | 'popover';
}

export const UiTooltip: FC<UiTooltipProps> = ({
    text,
    pages,
    initialPage = 0,
    children,
    sideOffset = 10,
    className,
    delay = 300,
    disabled = false,
    openOnFocus = true,
    suppressAfterClick = false,
    followCursor = false,
    interactive = false,
    closeOnScroll = true,
    side = 'bottom',
    align = 'end',
    triggerClassName,
    triggerElement = 'div',
    variant = 'auto'
}) => {
    const [open, setOpen] = useState(false);
    const [popoverPage, setPopoverPage] = useState(initialPage);
    const [cursorPosition, setCursorPosition] = useState<{ x: number; y: number } | null>(null);
    const timeoutRef = useRef<ReturnType<typeof setTimeout> | null>(null);
    const closeTimeoutRef = useRef<ReturnType<typeof setTimeout> | null>(null);
    const triggerRef = useRef<HTMLElement | null>(null);
    const popupRef = useRef<HTMLDivElement>(null);
    const suppressedUntilLeave = useRef(false);
    const isPointerInsideTriggerRef = useRef(false);
    const isPointerInsidePopupRef = useRef(false);

    useEffect(() => {
        if (!open) {
            setPopoverPage(initialPage);
        }
    }, [initialPage, open]);

    const hasPages = Boolean(pages && pages.length > 0);
    // Lógica simplificada: Si tiene pages, es popover. Si es un objeto (JSX), es themed. Si es string, es contrast.
    const isStringContent = typeof text === 'string';
    const resolvedVariant = variant === 'auto'
        ? (hasPages ? 'popover' : isStringContent ? 'contrast' : 'themed')
        : variant;
    const isPopover = resolvedVariant === 'popover';
    const effectiveInteractive = interactive || isPopover;

    const handleClose = useCallback(() => {
        if (timeoutRef.current) {
            clearTimeout(timeoutRef.current);
            timeoutRef.current = null;
        }

        if (closeTimeoutRef.current) clearTimeout(closeTimeoutRef.current);
        closeTimeoutRef.current = setTimeout(() => {
            if (isPopover) {
                if (isPointerInsidePopupRef.current || isPointerInsideTriggerRef.current) return;
                setOpen(false);
                return;
            }
            if (effectiveInteractive && popupRef.current?.contains(document.activeElement)) return;
            setOpen(false);
        }, isPopover ? 200 : 150);
    }, [effectiveInteractive, isPopover]);

    const handleOpen = useCallback(() => {
        if (disabled || suppressedUntilLeave.current) return;
        if (closeTimeoutRef.current) {
            clearTimeout(closeTimeoutRef.current);
            closeTimeoutRef.current = null;
        }
        if (timeoutRef.current) clearTimeout(timeoutRef.current);
        timeoutRef.current = setTimeout(() => {
            setOpen(true);
        }, delay);
    }, [disabled, delay]);

    const closeImmediately = useCallback(() => {
        if (timeoutRef.current) clearTimeout(timeoutRef.current);
        if (closeTimeoutRef.current) clearTimeout(closeTimeoutRef.current);
        timeoutRef.current = null;
        closeTimeoutRef.current = null;
        if (suppressAfterClick) suppressedUntilLeave.current = true;
        setOpen(false);
    }, [suppressAfterClick]);

    const dismissOnScroll = useCallback(() => {
        if (timeoutRef.current) clearTimeout(timeoutRef.current);
        if (closeTimeoutRef.current) clearTimeout(closeTimeoutRef.current);
        timeoutRef.current = null;
        closeTimeoutRef.current = null;
        setOpen(false);
    }, []);

    const handleMouseEnterPopup = useCallback(() => {
        isPointerInsidePopupRef.current = true;
        if (closeTimeoutRef.current) {
            clearTimeout(closeTimeoutRef.current);
            closeTimeoutRef.current = null;
        }
    }, []);

    const handleMouseLeavePopup = useCallback(() => {
        isPointerInsidePopupRef.current = false;
        handleClose();
    }, [handleClose]);

    useEffect(() => {
        if (disabled) {
            if (suppressAfterClick) suppressedUntilLeave.current = true;
            if (open) setOpen(false);
        }
        return () => {
            if (timeoutRef.current) clearTimeout(timeoutRef.current);
            if (closeTimeoutRef.current) clearTimeout(closeTimeoutRef.current);
        };
    }, [disabled, open, suppressAfterClick]);

    useEffect(() => {
        if (!open || !closeOnScroll) return;
        window.addEventListener('scroll', dismissOnScroll, true);
        return () => window.removeEventListener('scroll', dismissOnScroll, true);
    }, [closeOnScroll, dismissOnScroll, open]);

    useEffect(() => {
        if (!open || !isPopover) return;
        const handleDocumentPointerDown = (event: PointerEvent) => {
            const target = event.target as Node | null;
            if (!target) return;
            if (popupRef.current?.contains(target) || triggerRef.current?.contains(target)) return;
            isPointerInsidePopupRef.current = false;
            isPointerInsideTriggerRef.current = false;
            dismissOnScroll();
        };
        const handleDocumentKeyDown = (event: KeyboardEvent) => {
            if (event.key !== 'Escape') return;
            isPointerInsidePopupRef.current = false;
            isPointerInsideTriggerRef.current = false;
            dismissOnScroll();
        };
        document.addEventListener('pointerdown', handleDocumentPointerDown, true);
        document.addEventListener('keydown', handleDocumentKeyDown, true);
        return () => {
            document.removeEventListener('pointerdown', handleDocumentPointerDown, true);
            document.removeEventListener('keydown', handleDocumentKeyDown, true);
        };
    }, [dismissOnScroll, isPopover, open]);

    if (isPopover) {
        const popoverTriggerClass = cn("cursor-pointer", triggerClassName ? triggerClassName : "inline-flex w-fit");
        const closePopoverNow = () => {
            isPointerInsidePopupRef.current = false;
            isPointerInsideTriggerRef.current = false;
            dismissOnScroll();
        };

        return (
            <Popover.Root
                open={open && !disabled}
                onOpenChange={(isOpen, details) => {
                    if (!isOpen && (details.reason === 'outside-press' || details.reason === 'escape-key')) {
                        closePopoverNow();
                    }
                }}
            >
                <Popover.Trigger
                    ref={triggerRef as RefObject<HTMLButtonElement>}
                    nativeButton={false}
                    render={triggerElement === 'span'
                        ? <span className={popoverTriggerClass} />
                        : <div className={popoverTriggerClass} />}
                    onPointerEnter={() => {
                        isPointerInsideTriggerRef.current = true;
                        if (suppressAfterClick && !disabled) suppressedUntilLeave.current = false;
                        handleOpen();
                    }}
                    onPointerLeave={(event) => {
                        const nextTarget = event.relatedTarget;
                        if (nextTarget instanceof Node && popupRef.current?.contains(nextTarget)) {
                            isPointerInsideTriggerRef.current = false;
                            return;
                        }
                        isPointerInsideTriggerRef.current = false;
                        handleClose();
                    }}
                    onFocus={(event) => {
                        if (!openOnFocus) return;
                        try {
                            if (!event.currentTarget.matches(':focus-visible')) return;
                        } catch {
                            return;
                        }
                        handleOpen();
                    }}
                    onBlur={(event) => {
                        const nextTarget = event.relatedTarget;
                        if (nextTarget instanceof Node && popupRef.current?.contains(nextTarget)) return;
                        handleClose();
                    }}
                >
                    {children}
                </Popover.Trigger>

                <Popover.Portal>
                    <Popover.Positioner
                        side={side}
                        align={align}
                        sideOffset={sideOffset}
                        className="z-[99999]"
                    >
                        <Popover.Popup
                            ref={popupRef}
                            initialFocus={false}
                            finalFocus={false}
                            data-state={open ? "open" : "closed"}
                            className={cn(
                                "z-[99999] overflow-hidden rounded-2xl border border-zinc-200/80 bg-white text-xs text-zinc-900 shadow-[0_12px_36px_rgba(15,23,42,0.12)] outline-none transition-all duration-150",
                                className
                            )}
                            onPointerDown={(event) => event.stopPropagation()}
                            onPointerEnter={handleMouseEnterPopup}
                            onPointerLeave={(event) => {
                                const nextTarget = event.relatedTarget;
                                if (nextTarget instanceof Node && (popupRef.current?.contains(nextTarget) || triggerRef.current?.contains(nextTarget))) {
                                    return;
                                }
                                handleMouseLeavePopup();
                            }}
                        >
                            {hasPages ? (
                                <UiTooltipPopoverCard
                                    pages={pages!}
                                    initialPage={initialPage}
                                    pageIndex={popoverPage}
                                    onPageIndexChange={setPopoverPage}
                                />
                            ) : text}
                        </Popover.Popup>
                    </Popover.Positioner>
                </Popover.Portal>
            </Popover.Root>
        );
    }

    return (
        <Tooltip.Root
            open={open && !disabled}
            onOpenChange={(isOpen, details) => {
                if (!isOpen) {
                    if (isPopover && isPointerInsidePopupRef.current) return;
                    if (effectiveInteractive && (details.reason === 'trigger-focus' || details.reason === 'trigger-hover')) handleClose();
                    else setOpen(false);
                }
            }}
        >
            <Tooltip.Trigger
                render={triggerElement === 'span'
                    ? <span className={cn("cursor-pointer", triggerClassName ? triggerClassName : "inline-flex w-fit")} />
                    : <div className={cn("cursor-pointer", triggerClassName ? triggerClassName : "inline-flex w-fit")} />}
                onPointerEnter={(event) => {
                    if (suppressAfterClick && !disabled) suppressedUntilLeave.current = false;
                    if (followCursor) setCursorPosition({ x: event.clientX, y: event.clientY });
                    handleOpen();
                }}
                onPointerMove={followCursor ? (event) => {
                    setCursorPosition((current) => current?.x === event.clientX && current.y === event.clientY
                        ? current : { x: event.clientX, y: event.clientY });
                } : undefined}
                onPointerLeave={() => {
                    if (suppressAfterClick && !disabled) suppressedUntilLeave.current = false;
                    handleClose();
                }}
                onFocus={() => {
                    if (!openOnFocus) return;
                    if (followCursor) setCursorPosition(null);
                    handleOpen();
                }}
                onBlur={handleClose}
                onPointerDownCapture={isPopover ? undefined : closeImmediately}
                onClick={isPopover ? undefined : closeImmediately}
            >
                {children}
            </Tooltip.Trigger>

            <Tooltip.Portal>
                <Tooltip.Positioner
                    side={side}
                    align={align}
                    sideOffset={sideOffset}
                    positionMethod={followCursor ? 'fixed' : undefined}
                    anchor={followCursor && cursorPosition
                        ? { getBoundingClientRect: () => new DOMRect(cursorPosition.x, cursorPosition.y, 0, 0) }
                        : undefined}
                    className="z-[99999]"
                >
                    <Tooltip.Popup
                        ref={popupRef}
                        role="tooltip"
                        data-state={open ? "open" : "closed"}
                        className={cn(
                            "z-[99999] text-xs transition-all duration-150 overflow-hidden",
                            isPopover
                                ? "rounded-2xl border border-zinc-200/80 bg-white text-zinc-900 shadow-[0_12px_36px_rgba(15,23,42,0.12)]"
                                : resolvedVariant === 'contrast'
                                    ? "rounded-lg border border-primary-color bg-slate-900 text-white shadow-xl"
                                    : resolvedVariant === 'themed'
                                        ? "rounded-lg border border-soft bg-white text-primary-color shadow-xl"
                                        : "rounded-lg border border-soft bg-[var(--background-tooltip)] text-[var(--text-tooltip)] shadow-xl",
                            className
                        )}
                        onPointerEnter={handleMouseEnterPopup}
                        onPointerLeave={handleMouseLeavePopup}
                        onFocus={effectiveInteractive ? handleMouseEnterPopup : undefined}
                        onBlur={effectiveInteractive ? handleClose : undefined}
                    >
                        {isPopover ? (
                            hasPages ? (
                                <UiTooltipPopoverCard pages={pages!} initialPage={initialPage} />
                            ) : text
                        ) : resolvedVariant === 'contrast' ? (
                            <div className="py-1 px-2.5 leading-snug font-medium max-h-[300px] max-w-[500px] overflow-y-auto thin-scrollbar break-words">
                                {text}
                            </div>
                        ) : text}
                    </Tooltip.Popup>
                </Tooltip.Positioner>
            </Tooltip.Portal>
        </Tooltip.Root>
    );
};
