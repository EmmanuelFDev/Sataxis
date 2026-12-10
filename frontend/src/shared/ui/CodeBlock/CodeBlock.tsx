import { useState, useMemo } from 'react';
import { FileCode, ChevronDown, ChevronRight } from 'lucide-react';
import { cn } from '@/lib/utils';
import { CopyButton } from '@/shared/ui/Buttons/CopyButton';

export interface CodeBlockProps {
  /** Código a mostrar o estructura de objeto/array (auto-formateado a JSON) */
  code: string | Record<string, any> | any[];
  /** Lenguaje de programación */
  language?: 'json' | 'typescript' | 'javascript' | 'sql' | 'bash' | 'html' | 'xml' | string;
  /** Nombre de archivo opcional mostrado en la cabecera */
  filename?: string;
  /** Mostrar números de línea */
  showLineNumbers?: boolean;
  /** Habilitar botón de copiar al portapapeles */
  copyable?: boolean;
  /** Altura máxima con scroll */
  maxHeight?: string;
  /** Habilitar colapso del bloque */
  collapsible?: boolean;
  /** Estado de colapso inicial */
  defaultCollapsed?: boolean;
  /** Ajustar líneas largas (word-wrap) */
  wrapLines?: boolean;
  /** Clases CSS adicionales */
  className?: string;
}

/**
 * Función pura de resaltado de sintaxis JSON en modo claro empresarial.
 */
function highlightJson(jsonStr: string): string {
  const safeStr = jsonStr
    .replace(/&/g, '&amp;')
    .replace(/</g, '&lt;')
    .replace(/>/g, '&gt;');

  return safeStr.replace(
    /("(\\u[a-zA-Z0-9]{4}|\\[^u]|[^\\"])*"(\s*:)?|\b(true|false|null)\b|-?\d+(?:\.\d*)?(?:[eE][+\-]?\d+)?)/g,
    (match) => {
      let cls = 'text-purple-700'; // number
      if (/^"/.test(match)) {
        if (/:$/.test(match)) {
          cls = 'text-blue-700 font-semibold'; // key
        } else {
          cls = 'text-emerald-700'; // string
        }
      } else if (/true|false/.test(match)) {
        cls = 'text-amber-700 font-semibold'; // boolean
      } else if (/null/.test(match)) {
        cls = 'text-zinc-400 italic'; // null
      }
      return `<span class="${cls}">${match}</span>`;
    }
  );
}

/**
 * Componente CodeBlock empresarial en modo claro (Light Mode) con tokens del sistema.
 */
export function CodeBlock({
  code,
  language = 'json',
  filename,
  showLineNumbers = true,
  copyable = true,
  maxHeight = 'max-h-96',
  collapsible = false,
  defaultCollapsed = false,
  wrapLines = false,
  className,
}: CodeBlockProps) {
  const [collapsed, setCollapsed] = useState(defaultCollapsed);

  // Normalizar código como string
  const rawCode = useMemo(() => {
    if (typeof code === 'string') return code;
    try {
      return JSON.stringify(code, null, 2);
    } catch {
      return String(code);
    }
  }, [code]);

  const lines = useMemo(() => rawCode.split('\n'), [rawCode]);

  return (
    <div
      className={cn(
        'group relative rounded-xl border border-soft bg-zinc-50/60 text-zinc-900 font-mono text-xs overflow-hidden shadow-sm transition-all',
        className
      )}
    >
      {/* Cabecera del bloque */}
      <div className="flex items-center justify-between px-3.5 py-2 border-b border-soft bg-zinc-100/80 select-none">
        <div className="flex items-center gap-2 min-w-0">
          {collapsible && (
            <button
              type="button"
              onClick={() => setCollapsed(!collapsed)}
              className="p-0.5 rounded text-secondary-color hover:text-primary-color hover:bg-zinc-200 transition-colors border-none bg-transparent cursor-pointer"
            >
              {collapsed ? <ChevronRight className="size-3.5" /> : <ChevronDown className="size-3.5" />}
            </button>
          )}

          <FileCode className="size-3.5 text-secondary-color shrink-0" />

          {filename ? (
            <span className="font-sans font-medium text-xs text-primary-color truncate">{filename}</span>
          ) : (
            <span className="text-[11px] font-semibold tracking-wider uppercase text-secondary-color">
              {language}
            </span>
          )}
        </div>

        <div className="flex items-center gap-1">
          <span className="text-[10px] text-secondary-color font-sans mr-1">{lines.length} líneas</span>

          {copyable && (
            <CopyButton
              text={rawCode}
              label="Copiar"
              copiedLabel="Copiado"
              size="xs"
            />
          )}
        </div>
      </div>

      {/* Contenido de código */}
      {!collapsed && (
        <div className={cn('overflow-auto sataxis-custom-scrollbar p-3.5 leading-relaxed !bg-white !text-zinc-800', maxHeight)}>
          <div className="font-mono text-xs !bg-transparent !p-0 !m-0 !border-0">
            {lines.map((line, idx) => {
              const highlighted = language === 'json' ? highlightJson(line) : line;
              return (
                <div key={idx} className={cn('table-row', wrapLines && 'break-all')}>
                  {showLineNumbers && (
                    <span className="table-cell select-none text-right pr-4 text-zinc-400 font-mono text-[11px] w-8">
                      {idx + 1}
                    </span>
                  )}
                  <span
                    className="table-cell text-zinc-800 whitespace-pre"
                    dangerouslySetInnerHTML={{ __html: highlighted || ' ' }}
                  />
                </div>
              );
            })}
          </div>
        </div>
      )}
    </div>
  );
}
