import { Search, X } from "lucide-react";
import {
  memo,
  useEffect,
  useRef,
  useState,
  type KeyboardEvent,
  type MouseEvent as ReactMouseEvent,
} from "react";
import { cn } from "@/lib/utils";

export interface StaticSearchInputProps {
  id?: string;
  placeholder?: string;
  onSearchChange?: (value: string) => void;
  onSearch?: (value: string) => void;
  className?: string;
  value?: string;
  disabled?: boolean;
  maxLength?: number;
  searchMode?: "debounce" | "submit";
  debounceMs?: number;
  autoFocus?: boolean;
}

/**
 * Buscador estático siempre visible: capa de presentación liviana con debounce
 * opcional y limpieza rápida, sin estado ni listeners de expansión/colapso.
 */
export const StaticSearchInput = memo(function StaticSearchInput({
  id,
  placeholder = "Buscar...",
  onSearchChange,
  onSearch,
  className,
  value,
  disabled = false,
  maxLength = 50,
  searchMode = "debounce",
  debounceMs = 300,
  autoFocus = false,
}: StaticSearchInputProps) {
  const [localValue, setLocalValue] = useState(value ?? "");
  const [isFocused, setIsFocused] = useState(false);
  const inputRef = useRef<HTMLInputElement>(null);
  const onSearchRef = useRef(onSearch);
  const onSearchChangeRef = useRef(onSearchChange);
  const isInitialMount = useRef(true);
  const lastEmittedValueRef = useRef(value ?? "");

  useEffect(() => {
    if (value === undefined || value === lastEmittedValueRef.current) return;
    lastEmittedValueRef.current = value;
    setLocalValue(value);
  }, [value]);

  useEffect(() => {
    onSearchRef.current = onSearch;
    onSearchChangeRef.current = onSearchChange;
  }, [onSearch, onSearchChange]);

  useEffect(() => {
    if (isInitialMount.current) {
      isInitialMount.current = false;
      return;
    }
    if (searchMode !== "debounce") return;

    const timer = window.setTimeout(() => {
      if (lastEmittedValueRef.current === localValue) return;
      lastEmittedValueRef.current = localValue;
      onSearchRef.current?.(localValue);
      onSearchChangeRef.current?.(localValue);
    }, debounceMs);

    return () => window.clearTimeout(timer);
  }, [debounceMs, localValue, searchMode]);

  function handleKeyDown(event: KeyboardEvent<HTMLInputElement>) {
    if (event.key === "Enter" && searchMode === "submit") {
      event.preventDefault();
      lastEmittedValueRef.current = localValue;
      onSearchRef.current?.(localValue);
      onSearchChangeRef.current?.(localValue);
    } else if (event.key === "Escape" && localValue.length > 0) {
      event.preventDefault();
      setLocalValue("");
      if (searchMode === "submit") {
        lastEmittedValueRef.current = "";
        onSearchChangeRef.current?.("");
        onSearchRef.current?.("");
      }
    }
  }

  function handleClear(event: ReactMouseEvent) {
    event.stopPropagation();
    setLocalValue("");
    if (searchMode === "submit") {
      lastEmittedValueRef.current = "";
      onSearchChangeRef.current?.("");
      onSearchRef.current?.("");
    }
    inputRef.current?.focus();
  }

  return (
    <div
      className={cn(
        "flex h-9 items-center gap-1.5 px-2.5 bg-white border border-input-border-soft rounded-md w-full transition-colors",
        isFocused && "border-primary-color/40 shadow-xs",
        disabled && "opacity-60 cursor-not-allowed",
        className,
      )}
    >
      <Search className="w-3.5 h-3.5 text-placeholder-color shrink-0" aria-hidden="true" />
      <input
        id={id}
        ref={inputRef}
        type="text"
        name="searchFilter"
        value={localValue}
        onChange={(event) => {
          const nextValue = event.target.value;
          setLocalValue(nextValue);
          if (searchMode === "submit") {
            lastEmittedValueRef.current = nextValue;
            onSearchChange?.(nextValue);
          }
        }}
        onKeyDown={handleKeyDown}
        placeholder={placeholder}
        maxLength={maxLength}
        autoFocus={autoFocus}
        onFocus={() => setIsFocused(true)}
        onBlur={() => setIsFocused(false)}
        className="w-full bg-transparent text-sm pr-0 pl-0 rounded-none text-primary-color h-6 py-0 placeholder:text-placeholder-color outline-none border-none focus:ring-0"
        disabled={disabled}
        aria-label={id ? undefined : placeholder}
      />
      {localValue.length > 0 && !disabled && (
        <button
          type="button"
          onClick={handleClear}
          className="text-placeholder-color hover:text-primary-color p-0.5 rounded-full transition-colors shrink-0 cursor-pointer"
          title="Limpiar búsqueda"
          aria-label="Limpiar búsqueda"
        >
          <X className="w-3 h-3" />
        </button>
      )}
    </div>
  );
});

StaticSearchInput.displayName = "StaticSearchInput";

export default StaticSearchInput;
