import React from "react";
import { AnimatePresence, motion } from "framer-motion";
import type {
  FloatingContainerProps,
  FloatingPosition,
} from "./FloatingContainer.types";

function getPositionStyles(
  position: FloatingPosition,
  offset: number | { x: number; y: number }
): React.CSSProperties {
  const offsetX = typeof offset === "number" ? offset : offset.x;
  const offsetY = typeof offset === "number" ? offset : offset.y;

  switch (position) {
    case "top-left":
      return {
        top: offsetY,
        left: offsetX,
      };
    case "top-right":
      return {
        top: offsetY,
        right: offsetX,
      };
    case "bottom-left":
      return {
        bottom: offsetY,
        left: offsetX,
      };
    case "top-center":
      return {
        top: offsetY,
        left: "50%",
      };
    case "bottom-center":
      return {
        bottom: offsetY,
        left: "50%",
      };
    case "bottom-right":
    default:
      return {
        bottom: offsetY,
        right: offsetX,
      };
  }
}

function getInitialOffset(position: FloatingPosition) {
  if (position.startsWith("top")) return -16;
  return 16;
}

export function FloatingContainer({
  children,
  position = "bottom-right",
  open = true,
  zIndex = 9999,
  offset = 24,
  animate = true,
  className = "",
  style,
}: FloatingContainerProps) {
  const positionStyles = getPositionStyles(position, offset);
  const isCentered = position === "top-center" || position === "bottom-center";
  const initialY = getInitialOffset(position);

  return (
    <AnimatePresence>
      {open && (
        <motion.div
          role="region"
          aria-label="Floating Overlay"
          className={`fixed pointer-events-auto ${className}`}
          style={{
            zIndex,
            ...positionStyles,
            ...style,
          }}
          initial={
            animate
              ? {
                opacity: 0,
                scale: 0.94,
                x: isCentered ? "-50%" : 0,
                y: initialY,
              }
              : isCentered
                ? { x: "-50%" }
                : undefined
          }
          animate={{
            opacity: 1,
            scale: 1,
            x: isCentered ? "-50%" : 0,
            y: 0,
          }}
          exit={
            animate
              ? {
                opacity: 0,
                scale: 0.94,
                x: isCentered ? "-50%" : 0,
                y: initialY * 0.75,
                transition: { duration: 0.15 },
              }
              : undefined
          }
          transition={{
            type: "spring",
            stiffness: 420,
            damping: 28,
            mass: 0.8,
          }}
        >
          {children}
        </motion.div>
      )}
    </AnimatePresence>
  );
}

export default FloatingContainer;
