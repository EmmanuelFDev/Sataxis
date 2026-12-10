import React, { ButtonHTMLAttributes } from "react";
import { cn } from "@/lib/utils";
import { buttonVariants } from "../button";
import { Loader } from "../Loaders/Loader";
import './Buttons.css'
export const STATUS_COLORS = {
  active: {
    textColor: "rgba(14, 145, 104, 0.95)",
    glowColor: "rgba(57, 245, 179, 0.5)",
    outer: {
      border: "1px solid rgba(197, 246, 224, 0.9)",
      background: "rgba(13, 244, 175, 0.26)",
      boxShadow3d:
        "inset 0px 3px 1px -2px rgba(248, 254, 251, 0.68), inset 0px -2px 1px -1px rgba(204, 245, 225, 0.4), inset 2px 0px 0px -1px rgba(160, 234, 213,0.4), inset -2px 0px 0px -1px rgba(160, 234, 213,0.4)",
      boxShadow: "0px 5px 6px 0px rgba(175, 236, 219, 0.3)"
    },
    inner: {
      background:
        "linear-gradient(180deg, rgba(220, 255, 240, 0.1) 0%, rgba(88, 235, 176, 0.2) 100%)",
      boxShadow: "inset 0px -2px 1px -1px rgba(160, 234, 213,0.3)"
    },
    textShadow: "0px 1px 0px rgba(235, 247, 242, 0.41)",
    tooltipDot: {
      background: "linear-gradient(180deg, #60F5C5 0%, #39F5B3 100%)",
      boxShadow: "0px 0px 4px rgba(57, 245, 179, 0.6)"
    },
    tooltipDotInactive: {
      background: "linear-gradient(180deg, #60F5C5 0%, #39F5B3 100%)",
      boxShadow: "0px 0px 4px rgba(57, 245, 179, 0.6)"
    }
  },
  inactive: {
    textColor: "rgba(75, 85, 99, 0.95)",
    glowColor: "rgba(209, 213, 219, 0.25)",
    outer: {
      border: "1px solid rgba(229, 231, 235, 0.9)",
      background: "rgba(233, 234, 236, 0.17)",
      boxShadow3d:
        "inset 0px 3px 1px -2px rgba(255, 255, 255, 0.9), inset 0px -2px 1px -1px rgba(209, 213, 219, 0.12), inset 2px 0px 0px -1px rgba(229, 231, 235,0.6), inset -2px 0px 0px -1px rgba(229, 231, 235,0.6)",
      boxShadow: "0px 4px 5px 0px rgba(209, 213, 219, 0.25)"
    },
    inner: {
      background:
        "",
      boxShadow: ""
    },
    textShadow: "0px 1px 0px rgba(255, 255, 255, 0.41)",
    tooltipDot: {
      background: "linear-gradient(180deg, #D1D5DB 0%, #9CA3AF 100%)",
      boxShadow: "0px 0px 4px rgba(156, 163, 175, 0.6)"
    },
    tooltipDotInactive: {
      background: "linear-gradient(180deg, #D1D5DB 0%, #9CA3AF 100%)",
      boxShadow: "0px 0px 4px rgba(156, 163, 175, 0.6)"
    }
  },
  white: {
    textColor: "rgba(35, 29, 29, 0.95)",
    glowColor: "rgba(229, 231, 235, 0.35)",
    outer: {
      border: "1px solid rgba(57, 63, 75, 0.25)",
      background: "rgba(99, 100, 100, 0.1)",
      boxShadow3d:
        "inset 0px 3px 1px -2px rgba(255, 255, 255, 0.9), inset 2px 0px 0px -1px rgba(243, 244, 246,0.6), inset -2px 0px 0px -1px rgba(243, 244, 246,0.6)",
      boxShadow: "0px 4px 5px 0px rgba(229, 231, 235, 0.25)"
    },
    inner: {
      background:
        "linear-gradient(180deg, rgba(255, 255, 255, 1) 0%, rgba(177, 182, 193, 0.11) 100%)",
      boxShadow: "inset 0px -2px 1px -1px rgba(229, 231, 235, 0.3)"
    },
    textShadow: "0px 1px 0px rgba(255, 255, 255, 0.7)",
    tooltipDot: {
      background: "linear-gradient(180deg, #F3F4F6 0%, #E5E7EB 100%)",
      boxShadow: "0px 0px 4px rgba(229, 231, 235, 0.6)"
    },
    tooltipDotInactive: {
      background: "linear-gradient(180deg, #F3F4F6 0%, #E5E7EB 100%)",
      boxShadow: "0px 0px 4px rgba(229, 231, 235, 0.6)"
    }
  },
  lightGray: {
    textColor: "rgba(75, 85, 99, 0.95)",
    glowColor: "rgba(209, 213, 219, 0.25)",
    outer: {
      border: "1px solid rgba(229, 231, 235, 0.9)",
      background: "rgba(233, 234, 236, 0.17)",
      boxShadow3d:
        "inset 0px 3px 1px -2px rgba(255, 255, 255, 0.9), inset 0px -2px 1px -1px rgba(209, 213, 219, 0.12), inset 2px 0px 0px -1px rgba(229, 231, 235,0.6), inset -2px 0px 0px -1px rgba(229, 231, 235,0.6)",
      boxShadow: "0px 4px 5px 0px rgba(209, 213, 219, 0.25)"
    },
    inner: {
      background:
        "",
      boxShadow: ""
    },
    textShadow: "0px 1px 0px rgba(255, 255, 255, 0.8)",
    tooltipDot: {
      background: "linear-gradient(180deg, #60F5C5 0%, #39F5B3 100%)",
      boxShadow: "0px 0px 4px rgba(57, 245, 179, 0.6)"
    },
    tooltipDotInactive: {
      background: "linear-gradient(180deg, #D1D5DB 0%, #9CA3AF 100%)",
      boxShadow: "0px 0px 4px rgba(156, 163, 175, 0.6)"
    }
  },
  lightGrayNoShadow: {
    textColor: "rgba(75, 85, 99, 0.95)",
    glowColor: "rgba(209, 213, 219, 0.25)",
    outer: {
      border: "1px solid rgba(229, 231, 235, 0.9)",
      background: "rgba(243, 244, 246, 0.6)",
      boxShadow3d:
        "inset 0px 3px 1px -2px rgba(255, 255, 255, 0.9), inset 0px -2px 1px -1px rgba(209, 213, 219, 0.12), inset 2px 0px 0px -1px rgba(229, 231, 235,0.6), inset -2px 0px 0px -1px rgba(229, 231, 235,0.6)",
      boxShadow: ""
    },
    inner: {
      background:
        "",
      boxShadow: ""
    },
    textShadow: "0px 1px 0px rgba(255, 255, 255, 0.8)",
    tooltipDot: {
      background: "linear-gradient(180deg, #60F5C5 0%, #39F5B3 100%)",
      boxShadow: "0px 0px 4px rgba(57, 245, 179, 0.6)"
    },
    tooltipDotInactive: {
      background: "linear-gradient(180deg, #D1D5DB 0%, #9CA3AF 100%)",
      boxShadow: "0px 0px 4px rgba(156, 163, 175, 0.6)"
    }
  },
  lighterGrayNoShadow: {
    textColor: "rgba(75, 85, 99, 0.95)",
    glowColor: "rgba(209, 213, 219, 0.25)",
    outer: {
      border: "1px solid rgba(229, 231, 235, 0.9)",
      background: "rgba(243, 243, 248, 0.43)",
/*             background: "var(--sidebar-background)",
 */      boxShadow3d:
        "inset 0px 3px 1px -2px rgba(255, 255, 255, 0.9), inset 0px -2px 1px -1px rgba(209, 213, 219, 0.12), inset 2px 0px 0px -1px rgba(229, 231, 235,0.6), inset -2px 0px 0px -1px rgba(229, 231, 235,0.6)",
      boxShadow: ""
    },
    inner: {
      background:
        "",
      boxShadow: ""
    },
    textShadow: "0px 1px 0px rgba(255, 255, 255, 0.8)",
    tooltipDot: {
      background: "linear-gradient(180deg, #60F5C5 0%, #39F5B3 100%)",
      boxShadow: "0px 0px 4px rgba(57, 245, 179, 0.6)"
    },
    tooltipDotInactive: {
      background: "linear-gradient(180deg, #D1D5DB 0%, #9CA3AF 100%)",
      boxShadow: "0px 0px 4px rgba(156, 163, 175, 0.6)"
    }
  },
  transparent: {
    textColor: "rgba(75, 85, 99, 0.95)",
    glowColor: "rgba(209, 213, 219, 0.25)",
    outer: {
      border: "1px solid rgba(229, 231, 235, 0.2)",
      background: "transparent",
      boxShadow3d:
        "inset 0px 3px 1px -2px rgba(255, 255, 255, 0.43), inset 0px -2px 1px -1px rgba(228, 232, 238, 0.12), inset 2px 0px 0px -1px rgba(229, 231, 235, 0.1), inset -2px 0px 0px -1px rgba(229, 231, 235, 0.1)",
      boxShadow: ""
    },
    inner: {
      background: "transparent",
      boxShadow: "none"
    },
    textShadow: "none",
    tooltipDot: {
      background: "linear-gradient(180deg, #60F5C5 0%, #39F5B3 100%)",
      boxShadow: "0px 0px 4px rgba(57, 245, 179, 0.6)"
    },
    tooltipDotInactive: {
      background: "linear-gradient(180deg, #D1D5DB 0%, #9CA3AF 100%)",
      boxShadow: "0px 0px 4px rgba(156, 163, 175, 0.6)"
    }
  },
  black: {
    textColor: "rgba(251, 252, 252, 1)",
    glowColor: "rgba(156, 163, 175, 0.35)",
    outer: {
      border: "1px solid rgba(31, 41, 55, 0.95)",
      background: "rgba(3, 7, 18, 0.9)",
      boxShadow3d:
        "inset 0px 3px 1px -2px rgba(251, 252, 252, 0.9), inset 2px 0px 0px -1px rgba(243, 244, 246,0.6), inset -2px 0px 0px -1px rgba(243, 244, 246,0.6)",
      boxShadow: "0px 4px 5px 0px rgba(229, 231, 235, 0.25)"
    },
    inner: {
      background:
        "linear-gradient(180deg, rgba(61, 63, 68, 0.85) 0%, rgba(3, 7, 18, 0.95) 100%)",
      boxShadow: "inset 0px -2px 1px -1px rgba(0, 0, 0, 0.7)"
    },
    textShadow: "0px 1px 0px rgba(0, 0, 0, 0.9)",
    tooltipDot: {
      background: "linear-gradient(180deg, #9CA3AF 0%, #6B7280 100%)",
      boxShadow: "0px 0px 4px rgba(156, 163, 175, 0.6)"
    },
    tooltipDotInactive: {
      background: "linear-gradient(180deg, #9CA3AF 0%, #6B7280 100%)",
      boxShadow: "0px 0px 4px rgba(156, 163, 175, 0.6)"
    }
  },
  error: {
    textColor: "rgba(255, 255, 255, 1)",
    glowColor: "rgba(248, 113, 113, 0.5)",
    outer: {
      border: "1px solid rgba(185, 28, 28, 0.95)",
      background: "rgba(153, 27, 27, 0.9)",
      boxShadow3d:
        "inset 0px 3px 1px -2px rgba(255, 200, 200, 0.9), inset 2px 0px 0px -1px rgba(254, 202, 202, 0.6), inset -2px 0px 0px -1px rgba(254, 202, 202, 0.6)",
      boxShadow: "0px 4px 5px 0px rgba(239, 68, 68, 0.25)"
    },
    inner: {
      background:
        "linear-gradient(180deg, rgba(239, 68, 68, 0.85) 0%, rgba(153, 27, 27, 0.95) 100%)",
      boxShadow: "inset 0px -2px 1px -1px rgba(237, 83, 27, 0.4)"
    },
    textShadow: "0px 1px 0px rgba(0, 0, 0, 0.5)",
    tooltipDot: {
      background: "linear-gradient(180deg, #F87171 0%, #B91C1C 100%)",
      boxShadow: "0px 0px 4px rgba(248, 113, 113, 0.6)"
    },
    tooltipDotInactive: {
      background: "linear-gradient(180deg, #FCA5A5 0%, #F87171 100%)",
      boxShadow: "0px 0px 4px rgba(248, 113, 113, 0.6)"
    }
  },
  blue: {
    textColor: "rgba(29, 78, 216, 0.95)",
    glowColor: "rgba(96, 165, 250, 0.5)",
    outer: {
      border: "1px solid rgba(191, 219, 254, 0.9)",
      background: "rgba(96, 165, 250, 0.26)",
      boxShadow3d:
        "inset 0px 3px 1px -2px rgba(239, 246, 255, 0.7), inset 0px -2px 1px -1px rgba(224, 234, 248, 0.15), inset 2px 0px 0px -1px rgba(147, 197, 253,0.4), inset -2px 0px 0px -1px rgba(147, 197, 253,0.4)",
      boxShadow: "0px 5px 6px 0px rgba(147, 197, 253, 0.3)"
    },
    inner: {
      background:
        "linear-gradient(180deg, rgba(219, 234, 254, 1) 0%, rgba(96, 165, 250, 0.19) 100%)",
      boxShadow: "inset 0px -2px 1px -1px rgba(224, 234, 248, 0.23)"
    },
    textShadow: "0px 1px 0px rgba(239, 246, 255, 0.45)",
    tooltipDot: {
      background: "linear-gradient(180deg, #93C5FD 0%, #60A5FA 100%)",
      boxShadow: "0px 0px 4px rgba(96, 165, 250, 0.6)"
    },
    tooltipDotInactive: {
      background: "linear-gradient(180deg, #9CA3AF 0%, #6B7280 100%)",
      boxShadow: "0px 0px 4px rgba(156, 163, 175, 0.6)"
    }
  },
  purple: {
    textColor: "rgba(109, 40, 217, 0.95)",
    glowColor: "rgba(167, 139, 250, 0.5)",
    outer: {
      border: "1px solid rgba(221, 214, 254, 0.9)",
      background: "rgba(167, 139, 250, 0.26)",
      boxShadow3d:
        "inset 0px 3px 1px -2px rgba(245, 243, 255, 0.7), inset 0px -2px 1px -1px rgba(234, 228, 248, 0.15), inset 2px 0px 0px -1px rgba(196, 181, 253,0.4), inset -2px 0px 0px -1px rgba(196, 181, 253,0.4)",
      boxShadow: "0px 5px 6px 0px rgba(196, 181, 253, 0.3)"
    },
    inner: {
      background:
        "linear-gradient(180deg, rgba(237, 233, 254, 1) 0%, rgba(167, 139, 250, 0.19) 100%)",
      boxShadow: "inset 0px -2px 1px -1px rgba(234, 228, 248, 0.23)"
    },
    textShadow: "0px 1px 0px rgba(245, 243, 255, 0.45)",
    tooltipDot: {
      background: "linear-gradient(180deg, #C4B5FD 0%, #A78BFA 100%)",
      boxShadow: "0px 0px 4px rgba(167, 139, 250, 0.6)"
    },
    tooltipDotInactive: {
      background: "linear-gradient(180deg, #C4B5FD 0%, #A78BFA 100%)",
      boxShadow: "0px 0px 4px rgba(167, 139, 250, 0.6)"
    }
  },
  yellow: {
    textColor: "rgba(161, 98, 7, 0.95)",
    glowColor: "rgba(250, 204, 21, 0.5)",
    outer: {
      border: "1px solid rgba(254, 240, 138, 0.9)",
      background: "rgba(250, 204, 21, 0.26)",
      boxShadow3d:
        "inset 0px 3px 1px -2px rgba(254, 252, 232, 0.7), inset 0px -2px 1px -1px rgba(242, 218, 112, 0.25), inset 2px 0px 0px -1px rgba(253, 224, 71,0.4), inset -2px 0px 0px -1px rgba(253, 224, 71,0.4)",
      boxShadow: ""
    },
    inner: {
      background:
        "linear-gradient(180deg, rgba(254, 249, 195, 1) 0%, rgba(250, 204, 21, 0.19) 100%)",
      boxShadow: "inset 0px -2px 1px -1px rgba(245, 238, 210, 0.23)"
    },
    textShadow: "0px 1px 0px rgba(254, 252, 232, 0.45)",
    tooltipDot: {
      background: "linear-gradient(180deg, #FDE047 0%, #FACC15 100%)",
      boxShadow: "0px 0px 4px rgba(250, 204, 21, 0.6)"
    },
    tooltipDotInactive: {
      background: "linear-gradient(180deg, #9CA3AF 0%, #6B7280 100%)",
      boxShadow: "0px 0px 4px rgba(156, 163, 175, 0.6)"
    }
  },
  orange: {
    textColor: "rgba(194, 65, 12, 0.95)",
    glowColor: "rgba(251, 146, 60, 0.5)",
    outer: {
      border: "1px solid rgba(254, 215, 170, 0.9)",
      background: "rgba(251, 146, 60, 0.26)",
      boxShadow3d:
        "inset 0px 3px 1px -2px rgba(255, 247, 237, 0.7), inset 0px -2px 1px -1px rgba(246, 232, 217, 0.15), inset 2px 0px 0px -1px rgba(253, 186, 116,0.4), inset -2px 0px 0px -1px rgba(253, 186, 116,0.4)",
      boxShadow: "0px 5px 6px 0px rgba(253, 186, 116, 0.3)"
    },
    inner: {
      background:
        "linear-gradient(180deg, rgba(255, 237, 213, 1) 0%, rgba(251, 146, 60, 0.19) 100%)",
      boxShadow: "inset 0px -2px 1px -1px rgba(246, 232, 217, 0.23)"
    },
    textShadow: "0px 1px 0px rgba(255, 247, 237, 0.45)",
    tooltipDot: {
      background: "linear-gradient(180deg, #FDBA74 0%, #FB923C 100%)",
      boxShadow: "0px 0px 4px rgba(251, 146, 60, 0.6)"
    },
    tooltipDotInactive: {
      background: "linear-gradient(180deg, #FDBA74 0%, #FB923C 100%)",
      boxShadow: "0px 0px 4px rgba(251, 146, 60, 0.6)"
    }
  },
  red: {
    textColor: "rgba(185, 28, 28, 0.95)",
    glowColor: "rgba(248, 113, 113, 0.5)",
    outer: {
      border: "1px solid rgba(254, 202, 202, 0.9)",
      background: "rgba(254, 226, 226, 0.81)",
      boxShadow3d:
        "inset 0px 3px 1px -2px rgba(254, 242, 242, 0.5), inset 0px -2px 1px -1px rgba(246, 229, 229, 0.08), inset 2px 0px 0px -1px rgba(252, 165, 165,0.4), inset -2px 0px 0px -1px rgba(252, 165, 165,0.4)",
      boxShadow: "0px 5px 6px 0px rgba(252, 165, 165, 0.1)"
    },
    inner: {
      background:
        "linear-gradient(180deg, rgba(255, 255, 255, 0.15) 0%, rgba(254, 202, 202, 0.25) 100%)",
      boxShadow: "inset 0px -2px 1px -1px rgba(245, 229, 229, 0.23)"
    },
    textShadow: "0px 1px 0px rgba(254, 242, 242, 0.45)",
    tooltipDot: {
      background: "linear-gradient(180deg, #FCA5A5 0%, #F87171 100%)",
      boxShadow: "0px 0px 4px rgba(248, 113, 113, 0.6)"
    },
    tooltipDotInactive: {
      background: "linear-gradient(180deg, #FCA5A5 0%, #F87171 100%)",
      boxShadow: "0px 0px 4px rgba(248, 113, 113, 0.6)"
    }
  },
  red2:
  {
    textColor: "rgba(75, 85, 99, 0.95)",
    glowColor: "rgba(209, 213, 219, 0.25)",
    outer: {
      border: "1px solid rgba(229, 231, 235, 0.9)",
      background: "rgba(233, 234, 236, 0.17)",
      boxShadow3d:
        "inset 0px 3px 1px -2px rgba(255, 255, 255, 0.9), inset 0px -2px 1px -1px rgba(209, 213, 219, 0.12), inset 2px 0px 0px -1px rgba(229, 231, 235,0.6), inset -2px 0px 0px -1px rgba(229, 231, 235,0.6)",
      boxShadow: "0px 4px 5px 0px rgba(209, 213, 219, 0.25)"
    },
    inner: {
      background:
        "",
      boxShadow: ""
    },
    textShadow: "0px 1px 0px rgba(255, 255, 255, 0.8)",
    tooltipDot: {
      background: "linear-gradient(180deg, #FCA5A5 0%, #F87171 100%)",
      boxShadow: "0px 0px 4px rgba(248, 113, 113, 0.6)"
    },
    tooltipDotInactive: {
      background: "linear-gradient(180deg, #FCA5A5 0%, #F87171 100%)",
      boxShadow: "0px 0px 4px rgba(248, 113, 113, 0.6)"
    }
  },
};

interface ButtonProps extends ButtonHTMLAttributes<HTMLButtonElement> {
  variant?: "primary" | "secondary" | "outline" | "ghost" | "special" | "noStyle" | "accent" | "error" | "muted" | "rounded" | "pressed" | "transparent";
  size?: "default" | "xs" | "sm" | "sm2" | "md" | "lg" | "icon";  // Matching the size values in buttonVariants
  color?: string;
  disabled?: boolean;
  margin?: boolean;
  className?: string;
  type?: 'button' | 'submit' | 'reset';
  loading?: boolean;
  ref?: any;
  Id?: string;
  focusRing?: boolean;
}

const Button: React.FC<ButtonProps> = ({
  Id,
  variant = "primary",
  size = "default",
  ref,
  margin = false,
  focusRing = true,
  disabled = false,
  children,
  className = "",
  color = 'text-primary-color',
  type = 'button',
  loading = false,
  ...rest
}) => {

  if (variant == 'rounded') {
    return (
      <button
        type={type}
        disabled={disabled}
        id={Id}
        className={cn(
          buttonVariants({
            variant: "ghost",
            size: size
          }),
          disabled ? "opacity-50 cursor-not-allowed" : "", // Add styles for disabled state
          `text-sm rounded-full  ${disabled && 'opacity-50 cursor-not-allowed'} ${className}`
        )}
        {...rest}
      >
        {children}
      </button>
    )
  }

  if (variant == 'ghost') {
    return (
      <button
        type={type}
        disabled={disabled}
        ref={ref}
        id={Id}
        className={cn(
          buttonVariants({
            variant: "ghost",
            size: size
          }),
          disabled ? "opacity-50 cursor-not-allowed" : "", // Add styles for disabled state1
          "text-sm rounded-xl",
          focusRing
            ? "focus-visible:ring-2 focus-visible:ring-offset-2 focus-visible:ring-gray-200 focus:ring-2 focus:ring-offset-0 focus:ring-slate-900"
            : "focus-visible:ring-0 focus-visible:ring-offset-0 focus:ring-0 focus:ring-offset-0",
          disabled ? "opacity-50 cursor-not-allowed" : "",
          className,
        )}
        {...rest}
      >
        {children}
      </button>
    )
  }

  if (variant == 'special') {
    return (
      <button
        disabled={disabled}
        id={Id}
        className={cn(
          buttonVariants({
            variant: variant == 'special' ? "default" : "destructive",
            size: size
          }),
          disabled ? "opacity-50 cursor-not-allowed" : "", // Add styles for disabled state
          `text-sm rounded-md  ${disabled && 'opacity-50 cursor-not-allowed'} ${className}`
        )}
        {...rest}
      >
        {children}
      </button>
    )
  }


  if (variant == 'muted') {
    return (
      <button
        id={Id}
        type={type}
        disabled={disabled}
        className={cn(
          buttonVariants({
            variant: "secondary",
            size: size
          }),
          "squircle-button",
          disabled ? "opacity-50 cursor-not-allowed" : "", // Add styles for disabled state
          ` ${className} text-primary-color opacity-80 shrink-0 pl-2.5 pr-2.5 text-xs font-medium text-sidebar-foreground/70 outline-none ring-sidebar-ring border x-border-contrast-light button-style-muted `
        )}
        {...rest}
      >
        {children}
      </button>
    )
  }



  if (variant == 'accent') {
    return (
      <button
        id={Id}
        type={type}
        disabled={disabled}
        {...rest}
        className={` border x-border-contrast-light primary-color button-accent-text-color button-style-7 x-focus-ring text-sm rounded-md ${disabled && 'opacity-50 cursor-not-allowed'}
        ${loading ? 'opacity-50 cursor-not-allowed' : ''} ${className}`}
      >
        {children}
      </button>
    )
  }

  if (variant == 'transparent') {
    return (
      <button
        id={Id}
        type={type}
        disabled={disabled}
        className={cn(
          buttonVariants({
            variant: "transparent",
            size: size
          }),
          "bg-transparent border-none shadow-none text-sm font-medium text-secondary-color hover:text-primary-color transition-colors cursor-pointer",
          disabled ? "opacity-50 cursor-not-allowed" : "",
          className
        )}
        {...rest}
      >
        {children}
      </button>
    );
  }

  if (variant == 'noStyle') {

    return (
      <button
        id={Id}
        type={type}
        disabled={disabled}
        className={cn(
          buttonVariants({
            variant: "noStyle",
            size: size
          }),
          disabled ? "opacity-50 cursor-not-allowed" : "", // Add styles for disabled state
          `MuiBox-root text-sm font-medium text-primary-color opacity-80   ${className}`
        )}
        {...rest}
      >
        {children}
      </button>
    );
  }

  if (variant == 'outline') {
    return (
      <button
        id={Id}
        disabled={disabled}
        ref={ref}
        type="button"
        tabIndex={0}
        className={cn(
          buttonVariants({
            variant: "outline",
            size: size
          }),
          className,
          "relative inline-flex items-center justify-center squircle-button x-focus-ring transition-colors ",
          disabled ? "opacity-50 cursor-not-allowed" : "", // Add styles for disabled state
          " outline-none btn-outline-custom",
          focusRing && "x-focus-ring"
        )}
        {...rest}
      >
        {children}
      </button>
    )
  };

  if (variant === "pressed") {
    return (
      <button
        id={Id}
        type={type}
        tabIndex={0}
        disabled={disabled}
        className={cn(
          buttonVariants({
            size: size,
            variant: "pressed"
          }),
          "relative text-xs ring-0 bg-muted-color bg-muted ",
          disabled ? "opacity-50 cursor-not-allowed" : "",
          className
        )}
        onClick={rest.onClick}
        {...rest}
      >
        {children}
      </button>
    );
  }

  if (variant === "secondary") {
    return (
      <button
        id={Id}
        type={type}
        tabIndex={0}
        disabled={disabled}
        className={cn(
          buttonVariants({ size, variant: "secondary" }),
          "relative inline-flex items-center justify-center squircle-button transition-colors",
          disabled ? "opacity-50 cursor-not-allowed" : "",
          className
        )}
        {...rest}
      >
        {loading ? (
          <Loader type="spinner" color="currentColor" size={16} isLoading />
        ) : children}
      </button>
    );
  }


  if (variant === "primary" || variant === "error") {
    return (
      <button
        id={Id}
        type={type}
        tabIndex={0}
        disabled={disabled}
        className={cn(
          buttonVariants({
            size: size,
            variant: variant === "error" ? "destructive" : "noStyle"
          }),
          "relative inline-flex items-center justify-center squircle-button transition-colors focus-visible:ring-2 focus-visible:ring-offset-2 focus-visible:ring-slate-900 focus:ring-2 focus:ring-offset-2 focus:ring-slate-900",
          variant === "primary" && "btn-primary-custom",
          disabled ? "opacity-50 cursor-not-allowed" : "",
          className
        )}
        style={{
          ...rest.style,
          minWidth: size == 'sm' ? 'auto' : '82px',
          paddingLeft: "12px",
          paddingRight: "12px",
          display: "flex",
          alignItems: "center",
          justifyContent: "center",
          gap: "6px",
        }}
        {...rest}
      >
        {loading ? (
          <Loader type="spinner" color="currentColor" size={16} isLoading />
        ) : (
          <span className="flex gap-1 items-center font-medium text-sm justify-center">
            {children}
          </span>
        )}
      </button>
    );
  }

  return (
    <button
      id={Id}
      className={`${color} border select-none border-gray-300 focus:outline-none center align-center items-center justify-center flex hover:x-bg-contrast focus:${variant == 'secondary' || "outline" ? ' shrink-0 text-xs  font-medium text-sidebar-foreground/70 outline-none ring-sidebar-ring  border x-border-contrast-light text-primary-color button-style-1 rounded-md  false sm:flex hidden  ring-0 ' : 'ring-0'} focus:ring-gray-200 font-medium rounded-xl w-10 h-10 p-0 text-sm ${margin ? 'mr-2 mb-2' : ''} dark:bg-gray-800 dark:text-white  button button-${variant} button-${size} ${disabled ? 'opacity-50 ' : ''} ${className}`}
      disabled={disabled}
      tabIndex={0}
      type={type}
      style={{ maxWidth: '40px', maxHeight: '40px' }}
      {...rest}
    >
      {children}
    </button>
  );
};

export default Button;
