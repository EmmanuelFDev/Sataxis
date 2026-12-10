import { cn } from "@/lib/utils";
import { type ReactNode } from "react";

export interface TitleProps {
  children: ReactNode;
  as?: "h1" | "h2" | "h3" | "h4" | "h5" | "h6" | "span" | "div";
  size?: "xs" | "sm" | "base" | "lg" | "xl";
  className?: string;
}

export interface SubtitleProps {
  children: ReactNode;
  as?: "p" | "span" | "div";
  size?: "xs" | "sm" | "base";
  className?: string;
}

const TITLE_SIZES = {
  xs: "text-xs font-semibold",
  sm: "text-sm font-semibold",
  base: "text-base font-bold",
  lg: "text-lg font-bold tracking-tight",
  xl: "text-xl font-bold tracking-tight",
};

const SUBTITLE_SIZES = {
  xs: "text-[11px]",
  sm: "text-xs",
  base: "text-sm",
};

/**
 * Title: Componente tipográfico semántico universal para títulos de secciones, tarjetas y formularios.
 * Utiliza tokens semánticos del sistema (`text-primary-color`).
 */
export function Title({
  children,
  as: Component = "h4",
  size = "sm",
  className = "",
}: TitleProps) {
  return (
    <Component
      className={cn(
        "text-primary-color m-0 leading-tight",
        TITLE_SIZES[size],
        className
      )}
    >
      {children}
    </Component>
  );
}

/**
 * Subtitle: Componente tipográfico semántico universal para subtítulos y descripciones secundarias.
 * Utiliza tokens semánticos del sistema (`text-subtitle-color`).
 */
export function Subtitle({
  children,
  as: Component = "p",
  size = "sm",
  className = "",
}: SubtitleProps) {
  return (
    <Component
      className={cn(
        "text-subtitle-color m-0 mt-0.5 leading-normal",
        SUBTITLE_SIZES[size],
        className
      )}
    >
      {children}
    </Component>
  );
}

// Aliases para compatibilidad con formularios
export const FormTitle = Title;
export const FormSubtitle = Subtitle;
