import { Search, X } from "lucide-react";
import {
  memo,
  useEffect,
  useMemo,
  useRef,
  useState,
  type KeyboardEvent,
  type MouseEvent as ReactMouseEvent,
} from "react";
import { useKeyboardShortcuts } from "@/shared/hooks/useKeyboardShortcuts";
import { StaticSearchInput } from "./StaticSearchInput";

export { StaticSearchInput, type StaticSearchInputProps } from "./StaticSearchInput";

export interface ExpandableSearchInputProps {
  placeholder?: string;
  onSearchChange?: (value: string) => void;
  onSearch?: (value: string) => void;
  className?: string;
  value?: string;
  expanded?: boolean;
  disabled?: boolean;
  expandTrigger?: "hover" | "click";
  showSearchButton?: boolean;
  maxLength?: number;
  searchMode?: "debounce" | "submit";
  debounceMs?: number;
  preventCloseSelector?: string;
  variant?: "expandable" | "full" | "static";
  autoFocus?: boolean;
}

const ExpandableSearchInputInner = memo(function ExpandableSearchInputInner({
  placeholder = "Buscar...",
  onSearchChange,
  onSearch,
  className = "",
  value,
  expanded = false,
  expandTrigger = "click",
  disabled = false,
  showSearchButton = false,
  maxLength = 50,
  searchMode = "debounce",
  debounceMs = 300,
  preventCloseSelector,
  autoFocus = false,
}: Omit<ExpandableSearchInputProps, "variant">) {
  const [localValue, setLocalValue] = useState(value ?? "");
  const [isFocused, setIsFocused] = useState(false);
  const [isHovered, setIsHovered] = useState(false);
  const [isClicked, setIsClicked] = useState(false);
  const [isEditingKeyActive, setIsEditingKeyActive] = useState(false);
  const inputRef = useRef<HTMLInputElement>(null);
  const containerRef = useRef<HTMLDivElement>(null);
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
    if (searchMode !== "debounce" || isEditingKeyActive) return;

    const timer = window.setTimeout(() => {
      if (lastEmittedValueRef.current === localValue) return;
      lastEmittedValueRef.current = localValue;
      onSearchRef.current?.(localValue);
      onSearchChangeRef.current?.(localValue);
    }, debounceMs);

    return () => window.clearTimeout(timer);
  }, [debounceMs, isEditingKeyActive, localValue, searchMode]);

  const isExpanded =
    expanded ||
    isFocused ||
    localValue.length > 0 ||
    (expandTrigger === "click" ? isClicked : isHovered);

  useEffect(() => {
    if (expandTrigger !== "click" || !isClicked) return;

    function handleMouseDown(event: globalThis.MouseEvent) {
      const target = event.target as HTMLElement;
      if (preventCloseSelector && target.closest(preventCloseSelector)) return;
      if (containerRef.current?.contains(target)) return;
      setIsClicked(false);
      setIsFocused(false);
    }

    document.addEventListener("mousedown", handleMouseDown);
    return () => document.removeEventListener("mousedown", handleMouseDown);
  }, [expandTrigger, isClicked, preventCloseSelector]);

  // Atajo global '/' para enfocar el buscador (estilo GitHub / Linear / Jira)
  useKeyboardShortcuts(
    useMemo(
      () => ({
        "/": (e) => {
          if (disabled) return;
          e.preventDefault();
          setIsClicked(true);
          inputRef.current?.focus();
          inputRef.current?.select();
        },
      }),
      [disabled],
    ),
    {
      enabled: !disabled,
      ignoreFormInputs: true,
      ignoreWhenDialogOpen: true,
    },
  );

  function handleKeyDown(event: KeyboardEvent<HTMLInputElement>) {
    if (
      event.key === "Backspace" ||
      event.key === "Delete" ||
      (event.key.length === 1 && !event.ctrlKey && !event.altKey && !event.metaKey)
    ) {
      setIsEditingKeyActive(true);
    }

    if (event.key === "ArrowDown") {
      event.preventDefault();
      inputRef.current?.blur();
      window.dispatchEvent(new KeyboardEvent("keydown", { key: "ArrowDown", bubbles: true }));
    } else if (event.key === "Enter") {
      event.preventDefault();
      if (searchMode === "submit") {
        onSearchRef.current?.(localValue);
        onSearchChangeRef.current?.(localValue);
      }
      inputRef.current?.focus();
    } else if (event.key === "Escape") {
      event.preventDefault();
      if (localValue.length > 0) {
        setLocalValue("");
        if (searchMode === "submit") {
          onSearchChangeRef.current?.("");
          onSearchRef.current?.("");
        }
      }
      setIsClicked(false);
      setIsFocused(false);
      inputRef.current?.blur();
    }
  }

  function handleKeyUp(event: KeyboardEvent<HTMLInputElement>) {
    if (
      event.key === "Backspace" ||
      event.key === "Delete" ||
      (event.key.length === 1 && !event.ctrlKey && !event.altKey && !event.metaKey)
    ) {
      setIsEditingKeyActive(false);
    }
  }

  function handleIconClick(event: ReactMouseEvent) {
    if (expandTrigger !== "click") return;
    event.stopPropagation();
    setIsClicked((current) => {
      const next = !current;
      if (next) {
        setTimeout(() => inputRef.current?.focus(), 20);
      }
      return next;
    });
  }

  function handleClear(event: ReactMouseEvent) {
    event.stopPropagation();
    setLocalValue("");
    if (searchMode === "submit") {
      onSearchChangeRef.current?.("");
      onSearchRef.current?.("");
    }
    inputRef.current?.focus();
  }

  return (
    <div
      ref={containerRef}
      className={`expandableSearchInput ${
        !isExpanded
          ? "!border-none hover:bg-[var(--background-muted)] background-muted-hover cursor-pointer rounded-xl group"
          : "isExpanded bg-white/80 !border border-input-border-soft rounded-xl"
      } ${isFocused ? "isFocused" : ""} ${disabled ? "isDisabled" : ""} ${className}`.trim()}
      onMouseLeave={() => {
        if (expandTrigger === "hover") setIsHovered(false);
      }}
      onClick={() => {
        if (!disabled) {
          setIsClicked(true);
          inputRef.current?.focus();
        }
        if (expandTrigger === "hover") setIsHovered(true);
      }}
      title={placeholder ? `${placeholder} (Presiona / para buscar)` : "Buscar (/)"}
    >
      <div className="expandableSearchContent">
        <Search
          className={`expandableSearchIcon text-secondary-color transition-colors ${
            !isExpanded ? "group-hover:text-[var(--text-primary-color,#0f172a)]" : ""
          }`}
          onClick={handleIconClick}
          aria-hidden="true"
        />
        <input
          ref={inputRef}
          type="text"
          name="searchFilter"
          value={localValue}
          onChange={(event) => {
            const nextValue = event.target.value;
            setLocalValue(nextValue);
            if (searchMode === "submit") {
              onSearchChange?.(nextValue);
            }
          }}
          onKeyDown={handleKeyDown}
          onKeyUp={handleKeyUp}
          placeholder={isExpanded ? placeholder : ""}
          maxLength={maxLength}
          autoFocus={autoFocus}
          onFocus={() => setIsFocused(true)}
          onCompositionStart={() => setIsEditingKeyActive(true)}
          onCompositionEnd={() => setIsEditingKeyActive(false)}
          onBlur={() => {
            setIsEditingKeyActive(false);
            setIsFocused(false);
          }}
          className="expandableSearchInputField bg-transparent truncate border-none focus:ring-0 ring-0 focus:ring-offset-0 outline-none ring-0 focus:outline-none focus:ring-0"
          disabled={disabled}
          aria-label={placeholder}
        />
        {isExpanded && (showSearchButton || localValue.length > 0) && (
          <button
            type="button"
            onClick={handleClear}
            className="expandableSearchClear"
            title="Limpiar búsqueda"
            aria-label="Limpiar búsqueda"
          >
            <X aria-hidden="true" />
          </button>
        )}
      </div>
    </div>
  );
});

export const ExpandableSearchInput = memo(function ExpandableSearchInput({
  variant = "expandable",
  ...props
}: ExpandableSearchInputProps) {
  if (variant === "full" || variant === "static") {
    return (
      <StaticSearchInput
        placeholder={props.placeholder}
        onSearchChange={props.onSearchChange}
        onSearch={props.onSearch}
        className={props.className}
        value={props.value}
        disabled={props.disabled}
        maxLength={props.maxLength}
        searchMode={props.searchMode}
        debounceMs={props.debounceMs}
        autoFocus={props.autoFocus}
      />
    );
  }

  return <ExpandableSearchInputInner {...props} />;
});

ExpandableSearchInput.displayName = "ExpandableSearchInput";

export const SearchInput = ExpandableSearchInput;

export default ExpandableSearchInput;
