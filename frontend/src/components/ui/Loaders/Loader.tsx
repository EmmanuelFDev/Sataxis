import React, { useState, useEffect } from 'react';

interface LoaderProps {
  isLoading?: boolean;
  duration?: number; // kept for API compatibility, not used
  type?: 'envelope' | 'spinner' | 'text' | 'loader-1' | 'loader-2';
  centerTable?: boolean; // legacy: applies a default minHeight when true
  delay?: number;
  withWrapper?: boolean; // when true, render a centered wrapper div
  wrapperClassName?: string;
  wrapperStyle?: React.CSSProperties;
  minHeight?: string | number; // overrides default min height when provided
  speed?: number;
  size?: number;
  color?: string;
}

export const Loader: React.FC<LoaderProps> = ({
  isLoading = true,
  duration: _duration,
  type = 'loader-1',
  centerTable,
  delay = 0,
  withWrapper = true,
  wrapperClassName,
  wrapperStyle,
  minHeight,
  speed = 860,
  size = 24,
  color = 'var(--primary-color, #000000ff)'
}) => {
  const [hasDelayElapsed, setHasDelayElapsed] = useState(delay === 0);

  useEffect(() => {
    let timeoutId: number | undefined;

    if (isLoading) {
      if (delay === 0) {
        setHasDelayElapsed(true);
      } else {
        setHasDelayElapsed(false);
        timeoutId = window.setTimeout(() => setHasDelayElapsed(true), delay);
      }
    } else {
      setHasDelayElapsed(false);
    }

    return () => {
      if (timeoutId) window.clearTimeout(timeoutId);
    };
  }, [isLoading, delay]);

  if (!(isLoading && hasDelayElapsed)) return null;

  // Start CSS animations immediately on mount (we already waited the delay)
  const animationDelayStyle = { animationDelay: '0ms' } as const;

  let content: React.ReactNode = null;

  if (type === 'envelope') {
    content = (
      <div className="content-loader">
        <div className="envelope" style={{ cursor: 'default', ...animationDelayStyle }}></div>
        <div className="border-none shadow-envelope" style={animationDelayStyle}></div>
      </div>
    );
  }

  if (type === 'spinner') {
    content = (
      <>
        <Spinner speed={speed} size={size} color={color} ></Spinner>
      </>
    );
  }

  if (type === 'text') {
    content = <div className="border-none">Cargando...</div>;
  }

  if (type === 'loader-1') {
    content = (
      <div className="content-loader">
        <div className="border-none loader-1" style={animationDelayStyle}>
          <span style={animationDelayStyle}></span>
        </div>
      </div>
    );
  }

  if (type === 'loader-2') {
    content = <div className="loader-2 opacity-50" style={animationDelayStyle}></div>;
  }

  if (!withWrapper) return <>{content}</>;

  const computedMinHeight = minHeight ?? (centerTable ? '30vh' : undefined);

  return (
    <div
      className={`flex items-center justify-center w-full ${wrapperClassName ?? ''}`}
      style={{ minHeight: computedMinHeight, ...(wrapperStyle ?? {}) }}
    >
      <div className="flex flex-col items-center space-y-4">{content}</div>
    </div>
  );
};


interface SpinnerProps {
  size?: number | string;
  color?: string;
  speed?: number; // in ms
  paused?: boolean;
}

export function Spinner({
  size = 32,
  color = "var(--primary-color, #174ea6)",
  speed = 960, // default ~0.96s
  paused = false,
}: SpinnerProps) {
  const durationSec = speed / 1000;

  return (
    <div
      style={{
        ["--spinner-size" as any]: typeof size === "number" ? `${size}px` : size,
        ["--spinner-color" as any]: color,
        position: "relative",
        height: "var(--spinner-size,20px)",
        width: "var(--spinner-size,20px)",
      }}
    >
      <div
        style={{
          position: "relative",
          top: "50%",
          left: "50%",
          height: "var(--spinner-size,20px)",
          width: "var(--spinner-size,20px)",
        }}
      >
        {Array.from({ length: 12 }).map((_, i) => {
          const angle = i * 30;
          const delay = -(durationSec - i * (durationSec / 12));
          return (
            <div
              key={i}
              style={{
                animation: `fade ${durationSec}s linear infinite`,
                animationDelay: `${delay}s`,
                background: "var(--spinner-color, #333)",
                borderRadius: "6px",
                height: "8%",
                left: "-10%",
                position: "absolute",
                top: "-3.9%",
                width: "24%",
                transform: `rotate(${angle}deg) translate(146%)`,
                animationPlayState: paused ? "paused" : "running",
              }}
            />
          );
        })}
        <style>{`
          @keyframes fade {
            0% { opacity: 1; }
            100% { opacity: 0.15; }
          }
        `}</style>
      </div>
    </div>
  );
}

export default function DemoWrapper() {
  return (
    <div
      style={{
        background: "#fff",
        minHeight: "100vh",
        display: "flex",
        flexDirection: "column",
        alignItems: "center",
        justifyContent: "center",
        gap: "40px",
        padding: "40px",
      }}
    >
      <div style={{ textAlign: "center" }}>
        <p>Fast Spinner (speed = 860)</p>
        <Spinner size={32} color="#63635e" speed={860} />
      </div>
      <div style={{ textAlign: "center" }}>
        <p>Slower Spinner (speed = 1200ms)</p>
        <Spinner size={32} color="red" speed={1200} />
      </div>
    </div>
  );
}
