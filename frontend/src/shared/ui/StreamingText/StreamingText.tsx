import { useEffect, useState } from "react";
import "./StreamingText.css";
import type {
  StreamingTextAction,
  StreamingTextProps,
  StreamingTextSource,
  StreamingTextToken,
} from "./StreamingText.types";

const DEFAULT_WORD_MS = 55;
const DEFAULT_HOLD_MS = 2800;

/* ─── EXAMPLE MOCK DATA FOR REFERENCE ONLY ───
export const EXAMPLE_STREAMING_SOURCES: StreamingTextSource[] = [
  {
    name: "Scoop Data",
    domain: "scoopdata.io",
    href: "https://scoopdata.io/",
  },
  {
    name: "Trends Index",
    domain: "trends.google.com",
    href: "https://trends.google.com/trends/",
  },
];
───────────────────────────────────────────── */

const DEFAULT_ACTION_ICONS: StreamingTextAction[] = [
  {
    key: "copy",
    label: "Copiar texto",
    icon: (
      <svg
        width="14"
        height="14"
        viewBox="0 0 24 24"
        fill="none"
        stroke="currentColor"
        strokeWidth="2"
        strokeLinecap="round"
        strokeLinejoin="round"
        className="text-slate-600"
      >
        <rect width="14" height="14" x="8" y="8" rx="2" ry="2" />
        <path d="M4 16c-1.1 0-2-.9-2-2V4c0-1.1.9-2 2-2h10c1.1 0 2 .9 2 2" />
      </svg>
    ),
  },
  {
    key: "retry",
    label: "Regenerar respuesta",
    icon: (
      <svg
        width="14"
        height="14"
        viewBox="0 0 24 24"
        fill="none"
        stroke="currentColor"
        strokeWidth="2"
        strokeLinecap="round"
        strokeLinejoin="round"
        className="text-slate-600"
      >
        <path d="M21 12a9 9 0 1 1-2.64-6.36M21 3v6h-6" />
      </svg>
    ),
  },
  {
    key: "thumbs-up",
    label: "Útil",
    icon: (
      <svg
        width="14"
        height="14"
        viewBox="0 0 24 24"
        fill="none"
        stroke="currentColor"
        strokeWidth="2"
        strokeLinecap="round"
        strokeLinejoin="round"
        className="text-slate-600"
      >
        <path d="M14 9V5a3 3 0 0 0-3-3l-4 9v11h11.28a2 2 0 0 0 2-1.7l1.38-9a2 2 0 0 0-2-2.3zM7 22H4a2 2 0 0 1-2-2v-7a2 2 0 0 1 2-2h3" />
      </svg>
    ),
  },
  {
    key: "thumbs-down",
    label: "No útil",
    icon: (
      <svg
        width="14"
        height="14"
        viewBox="0 0 24 24"
        fill="none"
        stroke="currentColor"
        strokeWidth="2"
        strokeLinecap="round"
        strokeLinejoin="round"
        className="text-slate-600"
      >
        <path d="M10 15v4a3 3 0 0 0 3 3l4-9V2H5.72a2 2 0 0 0-2 1.7l-1.38 9a2 2 0 0 0 2 2.3zm7-13h3a2 2 0 0 1 2 2v7a2 2 0 0 1-2 2h-3" />
      </svg>
    ),
  },
];

import { HighlightedText } from '@/shared/ui/HighlightedText';

function SourceChip({ source }: { source: StreamingTextSource }) {
  return (
    <HighlightedText
      href={source.href || "#"}
      image={source.image}
      icon={source.icon}
      label={source.domain || source.name}
    />
  );
}

export function StreamingText({
  text,
  tokens: customTokens,
  sources = [],
  followUps = [],
  actions = DEFAULT_ACTION_ICONS,
  onFollowUpClick,
  onActionClick,
  wordMs = DEFAULT_WORD_MS,
  holdMs = DEFAULT_HOLD_MS,
  autoLoop = false,
  onComplete,
  resetKey,
  className = "",
  style,
}: StreamingTextProps) {
  const resolvedTokens: StreamingTextToken[] = customTokens
    ? customTokens
    : text
      ? text.split(" ").map((w) => ({ text: w }))
      : [];

  // Purely data-agnostic: if no tokens or text are provided, render nothing
  if (!resolvedTokens || resolvedTokens.length === 0) {
    return null;
  }

  const [count, setCount] = useState(0);
  const [sourcesOpen, setSourcesOpen] = useState(false);
  const done = count >= resolvedTokens.length;

  useEffect(() => {
    setCount(0);
  }, [resetKey]);

  useEffect(() => {
    if (done && !autoLoop) {
      onComplete?.();
      return;
    }
    const t = setTimeout(
      () => {
        setCount((c) => {
          if (c >= resolvedTokens.length) {
            return autoLoop ? 0 : c;
          }
          return c + 1;
        });
      },
      done ? holdMs : wordMs
    );
    return () => clearTimeout(t);
  }, [count, done, holdMs, wordMs, autoLoop, resolvedTokens.length, onComplete]);

  const visibleTokens = resolvedTokens.slice(0, count);

  return (
    <div
      key={resetKey ? String(resetKey) : undefined}
      className={`flex flex-col text-[13.5px] leading-relaxed text-slate-800 ${className}`}
      style={style}
    >
      {/* Streaming Prose */}
      <p className="min-h-[44px] transition-all duration-150">
        {visibleTokens.map((token, i) =>
          token.cite ? (
            <span
              key={`cite-${token.citeIndex ?? i}`}
              className="stream-in mx-1 inline-block align-baseline"
            >
              {sources[token.citeIndex ?? 0] && (
                <SourceChip source={sources[token.citeIndex ?? 0]} />
              )}
            </span>
          ) : (
            <span
              key={`tok-${i}`}
              className="stream-in inline"
            >
              {token.text}{" "}
            </span>
          )
        )}
        {!done && (
          <span
            className="streaming-cursor ml-0.5 inline-block h-3.5 w-0.5 translate-y-0.5 rounded-full bg-slate-800"
          />
        )}
      </p>

      {/* Action Icons & Sources Toggle Bar */}
      <div
        className="mt-3 flex items-center justify-between gap-2 border-t border-soft pt-2 transition-opacity duration-300"
        style={{ opacity: done ? 1 : 0, pointerEvents: done ? "auto" : "none" }}
      >
        {/* Left: Sources Dropdown Button */}
        {sources && sources.length > 0 ? (
          <button
            type="button"
            aria-expanded={sourcesOpen}
            onClick={() => setSourcesOpen((current) => !current)}
            className="flex items-center gap-1.5 rounded-md border border-slate-200/70 bg-slate-50/80 px-2.5 py-1 text-left transition-colors duration-150 hover:bg-muted cursor-pointer"
          >
            <span className="flex -space-x-1">
              {sources.slice(0, 3).map((s, idx) => (
                s.image ? (
                  <img
                    key={s.domain + idx}
                    src={s.image}
                    alt=""
                    className="size-3.5 rounded-full border border-white bg-muted object-cover"
                  />
                ) : (
                  <span
                    key={s.name + idx}
                    className="size-3.5 rounded-full border border-white bg-slate-200 text-[8px] flex items-center justify-center font-bold text-slate-600"
                  >
                    {s.name[0]}
                  </span>
                )
              ))}
            </span>
            <span className="text-[11.5px] font-semibold text-slate-700">
              {sources.length} fuentes
            </span>
            <svg
              width="11"
              height="11"
              viewBox="0 0 24 24"
              fill="none"
              stroke="currentColor"
              strokeWidth="2.5"
              className="text-placeholder-color ml-0.5 transition-transform duration-200"
              style={{ transform: sourcesOpen ? "rotate(180deg)" : "rotate(0)" }}
            >
              <path d="M6 9l6 6 6-6" />
            </svg>
          </button>
        ) : <div />}

        {/* Right: Action Buttons (Copy, Retry, Feedback) */}
        <div className="flex items-center gap-1">
          {actions.map((act) => (
            <button
              key={act.key}
              type="button"
              title={act.label}
              aria-label={act.label ?? act.key}
              onClick={() => {
                if (act.key === "retry") {
                  setCount(0);
                }
                act.onClick?.();
                onActionClick?.(act.key);
              }}
              className="flex size-7 items-center justify-center rounded-md border border-slate-200/60 bg-white text-slate-600 shadow-2xs transition-all duration-150 hover:bg-muted hover:text-slate-900 active:scale-95 cursor-pointer"
            >
              {act.icon}
            </button>
          ))}
        </div>
      </div>

      {/* Collapsible Sources Drawer */}
      {sources && sources.length > 0 && (
        <div
          className="grid transition-[grid-template-rows,opacity] duration-300"
          style={{
            gridTemplateRows: done && sourcesOpen ? "1fr" : "0fr",
            opacity: done && sourcesOpen ? 1 : 0,
            transitionTimingFunction: "cubic-bezier(0.23, 1, 0.32, 1)",
          }}
        >
          <div className="overflow-hidden">
            <div className="mt-2 flex flex-col rounded-lg border border-slate-200/80 bg-gray-50/70 p-1.5 gap-1">
              {sources.map((source, idx) => (
                <a
                  key={source.domain + idx}
                  href={source.href || "#"}
                  target="_blank"
                  rel="noreferrer"
                  className="no-underline flex items-center gap-2 rounded-md px-2 py-1 text-sm text-primary-color transition-colors duration-150 hover:bg-muted/70 hover:text-slate-900 cursor-pointer group"
                >
                  {source.image ? (
                    <img
                      src={source.image}
                      alt=""
                      className="size-4 rounded-xs object-cover shrink-0"
                    />
                  ) : (
                    <span className="size-4 rounded-xs bg-slate-200 flex items-center justify-center font-bold text-[9px] text-slate-700 shrink-0 select-none">
                      {source.name[0]}
                    </span>
                  )}
                  <span className="font-medium truncate group-hover:underline">{source.name}</span>
                  <span className="ml-auto font-mono text-xs text-placeholder-color group-hover:text-slate-500">
                    {source.domain}
                  </span>
                </a>
              ))}
            </div>
          </div>
        </div>
      )}

      {/* Follow-ups Suggestions */}
      {followUps && followUps.length > 0 && (
        <div
          className="mt-3.5 transition-opacity duration-300"
          style={{ opacity: done ? 1 : 0, pointerEvents: done ? "auto" : "none" }}
        >
          <p className="text-xs font-semibold uppercase tracking-wider text-placeholder-color mb-1">
            Preguntas sugeridas
          </p>
          <div className="flex flex-col gap-0.5">
            {followUps.map((promptText, i) => (
              <button
                key={promptText}
                type="button"
                onClick={() => onFollowUpClick?.(promptText, i)}
                className="-mx-1.5 flex items-center gap-2 rounded-md border-b border-soft px-2 py-1.5 text-left text-[12.5px] text-slate-700 transition-colors duration-150 hover:bg-muted/70 hover:text-slate-900 cursor-pointer last:border-none"
                style={
                  done
                    ? {
                      animation: `taskrows-fade-up 350ms cubic-bezier(0.23,1,0.32,1) ${i * 90
                        }ms both`,
                    }
                    : { opacity: 0 }
                }
              >
                <svg
                  width="12"
                  height="12"
                  viewBox="0 0 24 24"
                  fill="none"
                  stroke="currentColor"
                  strokeWidth="2.2"
                  strokeLinecap="round"
                  strokeLinejoin="round"
                  className="text-placeholder-color shrink-0"
                >
                  <polyline points="9 10 4 15 9 20" />
                  <path d="M20 4v7a4 4 0 0 1-4 4H4" />
                </svg>
                <span className="font-medium text-slate-800">{promptText}</span>
              </button>
            ))}
          </div>
        </div>
      )}
    </div>
  );
}

export default StreamingText;
