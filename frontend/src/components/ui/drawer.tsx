import * as React from "react"
import { Drawer as DrawerPrimitive } from "@base-ui/react/drawer"

import { cn } from "@/lib/utils"
import "./drawer.css"

type DrawerContextProps = {
  hasSnapPoints: boolean
  modal: DrawerPrimitive.Root.Props["modal"]
  showSwipeHandle: boolean
  swipeDirection: NonNullable<DrawerPrimitive.Root.Props["swipeDirection"]>
}

const DrawerContext = React.createContext<DrawerContextProps | null>(null)

function useDrawer() {
  const context = React.useContext(DrawerContext)

  if (!context) {
    throw new Error("useDrawer must be used within a Drawer.")
  }

  return context
}

function clamp(value: number, min: number, max: number): number {
  return Math.min(max, Math.max(min, value))
}

function readStoredDrawerSize(storageKey: string, min: number, max: number): number | null {
  if (typeof window === "undefined") return null
  try {
    const raw = window.localStorage.getItem(storageKey)
    const parsed = raw ? Number(raw) : Number.NaN
    return Number.isFinite(parsed) ? clamp(parsed, min, max) : null
  } catch {
    return null
  }
}

export interface UseDrawerResizeOptions {
  direction: "right" | "left" | "down" | "up"
  initialSize?: number
  minWidth?: number
  maxWidth?: number
  minHeight?: number
  maxHeight?: number
  storageKey?: string
  onResize?: (size: number) => void
  targetRef: React.RefObject<HTMLElement | null>
  enabled?: boolean
}

export interface UseDrawerResizeReturn {
  size: number | null
  isDragging: boolean
  handlePointerDown: (e: React.PointerEvent<HTMLDivElement>) => void
  resetSize: () => void
}

export function useDrawerResize({
  direction,
  initialSize,
  minWidth = 360,
  maxWidth,
  minHeight = 220,
  maxHeight,
  storageKey,
  onResize,
  targetRef,
  enabled = true,
}: UseDrawerResizeOptions): UseDrawerResizeReturn {
  const isHorizontal = direction === "right" || direction === "left"
  const defaultMin = isHorizontal ? minWidth : minHeight
  const defaultMax = isHorizontal
    ? (maxWidth ?? (typeof window !== "undefined" ? Math.max(minWidth, window.innerWidth - 32) : 1200))
    : (maxHeight ?? (typeof window !== "undefined" ? Math.max(minHeight, window.innerHeight - 32) : 900))

  const [size, setSize] = React.useState<number | null>(() => {
    if (storageKey) {
      const stored = readStoredDrawerSize(storageKey, defaultMin, defaultMax)
      if (stored !== null) return stored
    }
    return initialSize !== undefined ? clamp(initialSize, defaultMin, defaultMax) : null
  })
  const [isDragging, setIsDragging] = React.useState(false)

  // Sincronizar tamaño si cambia la clave de almacenamiento (ej. cambio de entidad o ruta)
  React.useEffect(() => {
    if (storageKey) {
      const stored = readStoredDrawerSize(storageKey, defaultMin, defaultMax)
      if (stored !== null) {
        setSize(stored)
        return
      }
    }
    setSize(initialSize !== undefined ? clamp(initialSize, defaultMin, defaultMax) : null)
  }, [storageKey, initialSize, defaultMin, defaultMax])

  const onResizeRef = React.useRef(onResize)
  onResizeRef.current = onResize

  const resetSize = React.useCallback(() => {
    setSize(initialSize !== undefined ? clamp(initialSize, defaultMin, defaultMax) : null)
    if (storageKey && typeof window !== "undefined") {
      try {
        window.localStorage.removeItem(storageKey)
      } catch {
        // Ignorar errores de localStorage
      }
    }
  }, [storageKey, initialSize, defaultMin, defaultMax])

  const handlePointerDown = React.useCallback(
    (e: React.PointerEvent<HTMLDivElement>) => {
      if (!enabled || e.button !== 0) return
      e.preventDefault()
      e.stopPropagation()

      // Si no tiene tamaño previo calculado, capturar el tamaño visible actual del drawer
      if (size === null && targetRef.current) {
        const rect = targetRef.current.getBoundingClientRect()
        const initialSize = isHorizontal ? rect.width : rect.height
        setSize(clamp(initialSize, defaultMin, defaultMax))
      }

      setIsDragging(true)
    },
    [enabled, size, targetRef, isHorizontal, defaultMin, defaultMax]
  )

  React.useEffect(() => {
    if (!isDragging || !enabled) return

    const previousCursor = document.body.style.cursor
    const previousUserSelect = document.body.style.userSelect
    document.body.style.cursor = isHorizontal ? "col-resize" : "row-resize"
    document.body.style.userSelect = "none"

    const onPointerMove = (event: PointerEvent) => {
      const windowW = window.innerWidth
      const windowH = window.innerHeight
      const currentMax = isHorizontal
        ? (maxWidth ?? Math.max(defaultMin, windowW - 32))
        : (maxHeight ?? Math.max(defaultMin, windowH - 32))

      let rawSize = 0
      switch (direction) {
        case "right":
          rawSize = windowW - event.clientX
          break
        case "left":
          rawSize = event.clientX
          break
        case "down":
          rawSize = windowH - event.clientY
          break
        case "up":
          rawSize = event.clientY
          break
      }

      const clamped = clamp(rawSize, defaultMin, currentMax)
      setSize(clamped)
      onResizeRef.current?.(clamped)
    }

    const onPointerUp = () => {
      setIsDragging(false)
      document.body.style.cursor = previousCursor
      document.body.style.userSelect = previousUserSelect
    }

    window.addEventListener("pointermove", onPointerMove, { passive: true })
    window.addEventListener("pointerup", onPointerUp)
    window.addEventListener("pointercancel", onPointerUp)

    return () => {
      document.body.style.cursor = previousCursor
      document.body.style.userSelect = previousUserSelect
      window.removeEventListener("pointermove", onPointerMove)
      window.removeEventListener("pointerup", onPointerUp)
      window.removeEventListener("pointercancel", onPointerUp)
    }
  }, [isDragging, enabled, isHorizontal, direction, defaultMin, maxWidth, maxHeight])

  // Persistir en localStorage si se proporciona storageKey
  React.useEffect(() => {
    if (!storageKey || size === null || typeof window === "undefined") return
    try {
      window.localStorage.setItem(storageKey, String(Math.round(size)))
    } catch {
      // Ignorar restricciones de almacenamiento local
    }
  }, [storageKey, size])

  return {
    size,
    isDragging,
    handlePointerDown,
    resetSize,
  }
}

function Drawer({
  modal = true,
  showSwipeHandle = false,
  snapPoints,
  swipeDirection = "down",
  onOpenChange,
  ...props
}: DrawerPrimitive.Root.Props & {
  showSwipeHandle?: boolean
}) {
  // La confirmación compartida debe poder recibir foco y clics sobre un drawer.
  // Base UI vuelve inerte el resto de la página mientras el drawer es modal.
  const [globalDialogOpen, setGlobalDialogOpen] = React.useState(false)
  React.useEffect(() => {
    const update = () => setGlobalDialogOpen(Boolean(document.querySelector('.sataxisGlobalDialog')))
    update()
    const observer = new MutationObserver(update)
    observer.observe(document.body, { childList: true, subtree: true })
    return () => observer.disconnect()
  }, [])
  const effectiveModal = globalDialogOpen ? false : modal
  const hasSnapPoints = snapPoints != null && snapPoints.length > 0
  const contextValue = React.useMemo(
    () => ({ hasSnapPoints, modal: effectiveModal, showSwipeHandle, swipeDirection }),
    [hasSnapPoints, effectiveModal, showSwipeHandle, swipeDirection]
  )

  return (
    <DrawerContext.Provider value={contextValue}>
      <DrawerPrimitive.Root
        data-slot="drawer"
        modal={effectiveModal}
        snapPoints={snapPoints}
        swipeDirection={swipeDirection}
        onOpenChange={(open, details) => {
          // La confirmación externa decide la salida; su clic no debe cerrar el drawer.
          if (!open && document.querySelector('.sataxisGlobalDialog')) { details.cancel(); return }
          onOpenChange?.(open, details)
        }}
        {...props}
      />
    </DrawerContext.Provider>
  )
}

function DrawerTrigger({ ...props }: DrawerPrimitive.Trigger.Props) {
  return <DrawerPrimitive.Trigger data-slot="drawer-trigger" {...props} />
}

function DrawerPortal({ ...props }: DrawerPrimitive.Portal.Props) {
  return <DrawerPrimitive.Portal data-slot="drawer-portal" {...props} />
}

function DrawerClose({ ...props }: DrawerPrimitive.Close.Props) {
  return <DrawerPrimitive.Close data-slot="drawer-close" {...props} />
}

function DrawerOverlay({
  className,
  ...props
}: DrawerPrimitive.Backdrop.Props) {
  return (
    <DrawerPrimitive.Backdrop
      data-slot="drawer-overlay"
      className={cn(
        "fixed inset-0 z-50 min-h-dvh modalBackdrop blur-[1px] opacity-[max(var(--drawer-overlay-min-opacity,0),calc(1-var(--drawer-swipe-progress)))] transition-opacity duration-450 ease-[cubic-bezier(0.32,0.72,0,1)] select-none data-ending-style:pointer-events-none data-ending-style:opacity-0 data-ending-style:duration-[calc(var(--drawer-swipe-strength)*400ms)] data-snap-points:[--drawer-overlay-min-opacity:0.5] data-starting-style:opacity-0 data-swiping:duration-0 supports-backdrop-filter:backdrop-blur-xs supports-[-webkit-touch-callout:none]:absolute",
        className
      )}
      {...props}
    />
  )
}

function DrawerSwipeHandle({
  className,
  ...props
}: React.ComponentProps<"div">) {
  return (
    <div
      data-slot="drawer-swipe-handle"
      aria-hidden="true"
      className={cn(
        "relative z-10 flex shrink-0 cursor-grab transition-opacity duration-200 group-data-nested-drawer-open/drawer-popup:opacity-0 group-data-nested-drawer-swiping/drawer-popup:opacity-100 group-data-[swipe-axis=x]/drawer-popup:h-full group-data-[swipe-axis=x]/drawer-popup:w-3 group-data-[swipe-axis=x]/drawer-popup:items-center group-data-[swipe-axis=y]/drawer-popup:h-3 group-data-[swipe-axis=y]/drawer-popup:w-full group-data-[swipe-axis=y]/drawer-popup:justify-center group-data-[swipe-direction=down]/drawer-popup:items-end group-data-[swipe-direction=left]/drawer-popup:order-last group-data-[swipe-direction=left]/drawer-popup:justify-start group-data-[swipe-direction=right]/drawer-popup:justify-end group-data-[swipe-direction=up]/drawer-popup:order-last group-data-[swipe-direction=up]/drawer-popup:items-start after:block after:shrink-0 after:rounded-full after:bg-muted group-data-[swipe-axis=x]/drawer-popup:after:h-[100px] group-data-[swipe-axis=x]/drawer-popup:after:w-1.5 group-data-[swipe-axis=y]/drawer-popup:after:h-1.5 group-data-[swipe-axis=y]/drawer-popup:after:w-[100px] active:cursor-grabbing",
        className
      )}
      {...props}
    />
  )
}

export interface DrawerResizeHandleProps extends React.ComponentProps<"div"> {
  direction?: "right" | "left" | "down" | "up"
  isDragging?: boolean
}

function DrawerResizeHandle({
  className,
  direction = "right",
  isDragging = false,
  ...props
}: DrawerResizeHandleProps) {
  const axis = direction === "down" || direction === "up" ? "y" : "x"

  return (
    <div
      className={cn("drawerResizeHandle", isDragging && "isDragging", className)}
      data-direction={direction}
      data-axis={axis}
      role="separator"
      aria-orientation={axis === "x" ? "vertical" : "horizontal"}
      aria-label="Redimensionar panel lateral"
      title="Arrastrar para redimensionar (doble clic para restablecer)"
      {...props}
    >
      <div className="drawerResizeLine" />
    </div>
  )
}

export interface DrawerContentProps extends DrawerPrimitive.Popup.Props {
  resizable?: boolean
  minWidth?: number
  maxWidth?: number
  minHeight?: number
  maxHeight?: number
  storageKey?: string
  onResize?: (size: number) => void
}

function DrawerContent({
  className,
  children,
  resizable = true,
  minWidth = 360,
  maxWidth,
  minHeight = 220,
  maxHeight,
  storageKey,
  onResize,
  style,
  ...props
}: DrawerContentProps) {
  const { hasSnapPoints, modal, showSwipeHandle, swipeDirection } = useDrawer()
  const swipeAxis =
    swipeDirection === "down" || swipeDirection === "up" ? "y" : "x"
  const hasCustomRounded =
    typeof className === "string" && /(?:^|\s)rounded(?:-|\s|$)/.test(className)
  const hasCustomBorder =
    typeof className === "string" && /(?:^|\s)border(?:-|\s|$)/.test(className)

  const popupRef = React.useRef<HTMLDivElement | null>(null)

  const {
    size: resizedSize,
    isDragging,
    handlePointerDown,
    resetSize,
  } = useDrawerResize({
    direction: swipeDirection,
    minWidth,
    maxWidth,
    minHeight,
    maxHeight,
    storageKey,
    onResize,
    targetRef: popupRef,
    enabled: resizable !== false,
  })

  // Estilos dinámicos calculados cuando el usuario redimensiona
  const dynamicSizeStyle = React.useMemo<DrawerPrimitive.Popup.Props["style"]>(() => {
    if (resizedSize === null) return style

    const overrideStyle: React.CSSProperties =
      swipeAxis === "x"
        ? ({
            width: `${resizedSize}px`,
            maxWidth: "100vw",
            "--drawer-content-width": `${resizedSize}px`,
            ...(isDragging ? { transition: "none !important" } : {}),
          } as React.CSSProperties)
        : ({
            height: `${resizedSize}px`,
            maxHeight: "100vh",
            "--drawer-content-height": `${resizedSize}px`,
            ...(isDragging ? { transition: "none !important" } : {}),
          } as React.CSSProperties)

    if (typeof style === "function") {
      return (state) => ({
        ...style(state),
        ...overrideStyle,
      })
    }

    return {
      ...style,
      ...overrideStyle,
    }
  }, [resizedSize, swipeAxis, style, isDragging])

  return (
    <DrawerPortal data-slot="drawer-portal">
      {modal === true && (
        <DrawerOverlay data-snap-points={hasSnapPoints ? "" : undefined} />
      )}
      <DrawerPrimitive.Viewport
        data-slot="drawer-viewport"
        data-modal={modal}
        className="pointer-events-none fixed inset-0 z-50 select-none data-[modal=true]:pointer-events-auto"
      >
        <DrawerPrimitive.Popup
          ref={popupRef}
          data-slot="drawer-popup"
          data-swipe-axis={swipeAxis}
          data-snap-points={hasSnapPoints ? "" : undefined}
          data-resizing={isDragging ? "true" : undefined}
          style={dynamicSizeStyle}
          className={cn(
            // Base.
            "group/drawer-popup pointer-events-auto fixed z-50 m-(--drawer-inset,0px) flex h-(--drawer-content-height) max-h-(--drawer-content-max-height,none) min-h-0 w-(--drawer-content-width,auto) transform-[translate3d(var(--translate-x,0px),var(--translate-y,0px),0)_scale(var(--stack-scale))] flex-col bg-popover text-sm text-popover-foreground transition-[transform,height,opacity,filter] duration-450 ease-[cubic-bezier(0.22,1,0.36,1)] will-change-transform outline-none select-none [interpolate-size:allow-keywords]",
            isDragging && "isResizing",
            !hasCustomRounded &&
              "data-[swipe-direction=down]:rounded-t-xl data-[swipe-direction=left]:rounded-r-xl data-[swipe-direction=right]:rounded-l-xl data-[swipe-direction=up]:rounded-b-xl",
            !hasCustomBorder &&
              "data-[swipe-direction=down]:border-t data-[swipe-direction=left]:border-r data-[swipe-direction=right]:border-l data-[swipe-direction=up]:border-b",
            // Nested.
            "data-nested-drawer-open:overflow-hidden data-nested-drawer-open:brightness-95",
            // Bleed.
            "after:pointer-events-none after:absolute after:bg-(--drawer-bleed-background,var(--color-popover)) data-[swipe-axis=x]:after:inset-y-0 data-[swipe-axis=x]:after:w-(--bleed) data-[swipe-axis=y]:after:inset-x-0 data-[swipe-axis=y]:after:h-(--bleed) data-[swipe-direction=down]:after:top-full data-[swipe-direction=left]:after:right-full data-[swipe-direction=right]:after:left-full data-[swipe-direction=up]:after:bottom-full",
            // Sizing.
            "[--drawer-content-height:var(--drawer-height,auto)] data-[swipe-axis=x]:[--drawer-content-width:75%] data-[swipe-axis=y]:[--drawer-content-max-height:calc(100dvh-6rem)] data-[swipe-axis=y]:data-snap-points:[--drawer-content-height:100dvh] data-[swipe-axis=x]:sm:[--drawer-content-width:24rem]",
            // Stack.
            "[--bleed:3rem] [--peek:1rem] [--stack-height:var(--drawer-frontmost-height,var(--drawer-height,0px))] [--stack-peek-offset:max(0px,calc((var(--nested-drawers)-var(--stack-progress))*var(--peek)))] [--stack-progress:clamp(0,var(--drawer-swipe-progress),1)] [--stack-scale-base:max(0,calc(1-(var(--nested-drawers)*var(--stack-step))))] [--stack-scale:clamp(0,calc(var(--stack-scale-base)+(var(--stack-step)*var(--stack-progress))),1)] [--stack-shrink:calc(1-var(--stack-scale))] [--stack-step:0.05]",
            // Transitions.
            "data-ending-style:transform-(--closed-transform) data-ending-style:opacity-[0.9999] data-ending-style:duration-[calc(var(--drawer-swipe-strength)*400ms)] data-nested-drawer-swiping:duration-0 data-ending-style:data-nested-drawer-swiping:duration-[calc(var(--drawer-swipe-strength)*400ms)] data-starting-style:transform-(--closed-transform) data-swiping:duration-0 data-ending-style:data-swiping:duration-[calc(var(--drawer-swipe-strength)*400ms)]",
            // Axis: y.
            "data-[swipe-axis=y]:inset-x-0 data-[swipe-axis=y]:data-nested-drawer-open:h-(--stack-height)",
            // Axis: x.
            "data-[swipe-axis=x]:inset-y-0 data-[swipe-axis=x]:flex-row",
            // Direction: down.
            "data-[swipe-direction=down]:bottom-0 data-[swipe-direction=down]:origin-bottom data-[swipe-direction=down]:[--closed-transform:translate3d(0,calc(100%+var(--drawer-inset,0px)+2px),0)] data-[swipe-direction=down]:[--translate-y:calc(var(--drawer-snap-point-offset,0px)+var(--drawer-swipe-movement-y)-var(--stack-peek-offset)-(var(--stack-shrink)*var(--stack-height)))]",
            // Direction: up.
            "data-[swipe-direction=up]:top-0 data-[swipe-direction=up]:origin-top data-[swipe-direction=up]:[--closed-transform:translate3d(0,calc(-100%-var(--drawer-inset,0px)-2px),0)] data-[swipe-direction=up]:[--translate-y:calc(var(--drawer-snap-point-offset,0px)+var(--drawer-swipe-movement-y)+var(--stack-peek-offset)+(var(--stack-shrink)*var(--stack-height)))]",
            // Direction: left.
            "data-[swipe-direction=left]:left-0 data-[swipe-direction=left]:origin-left data-[swipe-direction=left]:[--closed-transform:translate3d(calc(-100%-var(--drawer-inset,0px)-2px),0,0)] data-[swipe-direction=left]:[--translate-x:calc(var(--drawer-swipe-movement-x)+var(--stack-peek-offset)+(var(--stack-shrink)*100%))]",
            // Direction: right.
            "data-[swipe-direction=right]:right-0 data-[swipe-direction=right]:origin-right data-[swipe-direction=right]:[--closed-transform:translate3d(calc(100%+var(--drawer-inset,0px)+2px),0,0)] data-[swipe-direction=right]:[--translate-x:calc(var(--drawer-swipe-movement-x)-var(--stack-peek-offset)-(var(--stack-shrink)*100%))]",
            className
          )}
          {...props}
        >
          {resizable !== false && (
            <DrawerResizeHandle
              direction={swipeDirection}
              isDragging={isDragging}
              onPointerDown={handlePointerDown}
              onDoubleClick={resetSize}
            />
          )}
          {showSwipeHandle && <DrawerSwipeHandle />}
          <DrawerPrimitive.Content
            data-slot="drawer-content"
            className={cn(
              "flex min-h-0 flex-1 flex-col overflow-hidden overscroll-contain rounded-[inherit] transition-opacity duration-300 ease-[cubic-bezier(0.45,1.005,0,1.005)] select-text group-data-nested-drawer-open/drawer-popup:opacity-0 group-data-nested-drawer-swiping/drawer-popup:opacity-100 group-data-swiping/drawer-popup:select-none"
            )}
          >
            {children}
          </DrawerPrimitive.Content>
        </DrawerPrimitive.Popup>
      </DrawerPrimitive.Viewport>
    </DrawerPortal>
  )
}

function DrawerHeader({ className, ...props }: React.ComponentProps<"div">) {
  return (
    <div
      data-slot="drawer-header"
      className={cn(
        "flex shrink-0 flex-col gap-0.5 p-4 pb-0 group-data-[swipe-axis=y]/drawer-popup:text-center md:gap-1.5 md:text-left",
        className
      )}
      {...props}
    />
  )
}

function DrawerFooter({ className, ...props }: React.ComponentProps<"div">) {
  return (
    <div
      data-slot="drawer-footer"
      className={cn("mt-auto flex shrink-0 flex-col gap-2 p-4 pt-0", className)}
      {...props}
    />
  )
}

function DrawerTitle({ className, ...props }: DrawerPrimitive.Title.Props) {
  return (
    <DrawerPrimitive.Title
      data-slot="drawer-title"
      className={cn("font-medium text-foreground mt-0 mb-0", className)}
      {...props}
    />
  )
}

function DrawerDescription({
  className,
  ...props
}: DrawerPrimitive.Description.Props) {
  return (
    <DrawerPrimitive.Description
      data-slot="drawer-description"
      className={cn("text-sm text-balance text-muted-foreground", className)}
      {...props}
    />
  )
}

export {
  Drawer,
  DrawerPortal,
  DrawerOverlay,
  DrawerSwipeHandle,
  DrawerResizeHandle,
  DrawerTrigger,
  DrawerClose,
  DrawerContent,
  DrawerHeader,
  DrawerFooter,
  DrawerTitle,
  DrawerDescription,
}
