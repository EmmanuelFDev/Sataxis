import { useEffect, useId, useMemo, useState } from "react";
import {
  InfiniteSelectRoot,
  InfiniteSelectTrigger,
  InfiniteSelectPortal,
  InfiniteSelectMenu,
  InfiniteScrollListBox,
} from "@/components/ui/selects/InfiniteSelect";
import { SelectItem } from "@/components/ui/select";
import { usePeopleOptionsQuery } from "../hooks/usePeopleOptionsQuery";
import type { Person } from '../domain/types/personTypes';
import { formatPersonFullName } from '../form/domain/personPresentation';
import { EmptyEntityCreateLink } from '@/shared/navigation/EmptyEntityCreateLink';

export interface PersonSelectProps {
  id?: string;
  value: string;
  onChange: (personId: string, person?: Person) => void;
  disabled?: boolean;
  className?: string;
  placeholder?: string;
  selectedLabel?: string;
  error?: string;
}

export function PersonSelect({
  id,
  value,
  onChange,
  disabled = false,
  className = "",
  placeholder = "Sin asignar",
  selectedLabel,
  error,
}: PersonSelectProps) {
  const [searchTerm, setSearchTerm] = useState("");
  const [debouncedSearch, setDebouncedSearch] = useState("");

  // Debounce search term to avoid spamming network requests
  useEffect(() => {
    const handler = setTimeout(() => {
      setDebouncedSearch(searchTerm);
    }, 300);
    return () => clearTimeout(handler);
  }, [searchTerm]);

  const {
    data: people,
    isLoading,
    isError,
    fetchNextPage,
    hasNextPage,
    isFetchingNextPage,
    refetch,
  } = usePeopleOptionsQuery(debouncedSearch);

  const [cachedLabel, setCachedLabel] = useState<{ id: string; label: string } | null>(null);

  const activeLabel = useMemo(() => {
    if (value) {
      const person = people.find(person => String(person.id) === String(value));
      if (person) return formatPersonFullName(person);
    }
    return selectedLabel || (cachedLabel?.id === value ? cachedLabel.label : "");
  }, [value, people, selectedLabel, cachedLabel]);

  useEffect(() => {
    if (!value) { setCachedLabel(null); return; }
    if (activeLabel) setCachedLabel(current => current?.id === value && current.label === activeLabel
      ? current : { id: value, label: activeLabel });
  }, [value, activeLabel]);

  const isSelectedLoaded = useMemo(() => {
    if (!value) return true;
    return people.some(person => String(person.id) === String(value));
  }, [value, people]);

  const [isOpen, setIsOpen] = useState(false);
  const selectId = useId();

  useEffect(() => {
    const handleCloseOthers = (e: Event) => {
      const customEvent = e as CustomEvent<{ id: string }>;
      if (customEvent.detail?.id !== selectId) {
        setIsOpen(false);
      }
    };
    window.addEventListener('sataxis-select-opened', handleCloseOthers);
    return () => window.removeEventListener('sataxis-select-opened', handleCloseOthers);
  }, [selectId]);

  const handleOpenChange = (nextOpen: boolean) => {
    setIsOpen(nextOpen);
    if (nextOpen) {
      void refetch();
      window.dispatchEvent(new CustomEvent('sataxis-select-opened', { detail: { id: selectId } }));
    }
  };

  return (
    <InfiniteSelectRoot
      value={value || ""}
      onValueChange={(val) => {
        const personId = val === '' ? '' : val;
        onChange(personId, people.find(person => String(person.id) === personId));
      }}
      disabled={disabled}
      open={isOpen}
      onOpenChange={handleOpenChange}
      searchTerm={searchTerm}
      setSearchTerm={setSearchTerm}
      isLoading={isLoading}
      isFetchingNextPage={isFetchingNextPage}
      hasNextPage={hasNextPage}
      fetchNextPage={fetchNextPage}
      selectedLabel={activeLabel}
    >
      <InfiniteSelectTrigger id={id} className={className} placeholder={placeholder} hasError={Boolean(error)} />
      {isOpen && (
        <InfiniteSelectPortal>
          <InfiniteSelectMenu searchPlaceholder="Buscar identidad...">
            <InfiniteScrollListBox>
              {/* Option for unassigned */}
              {!searchTerm.trim() && (
                <SelectItem value="">{placeholder}</SelectItem>
              )}

              {/* Dummy option for the selected item if it hasn't been loaded in the paginated page yet */}
              {!isSelectedLoaded && value && selectedLabel && (
                <SelectItem value={value} className="hidden">
                  {selectedLabel}
                </SelectItem>
              )}

              {/* Render loaded people */}
              {people.map((person: Person) => (
                <SelectItem key={String(person.id)} value={String(person.id)}>
                  {formatPersonFullName(person)}
                </SelectItem>
              ))}

              {/* Status/Loading items */}
              {isLoading && (
                <div className="p-4 text-center text-xs text-muted-foreground">
                  Cargando identidades...
                </div>
              )}
              {isError && (
                <div className="p-4 text-center text-xs text-red-500">
                  Error al cargar identidades
                </div>
              )}
              {!isLoading && people.length === 0 && (
                <div className="flex flex-wrap items-center justify-center gap-x-1.5 gap-y-1 p-4 text-center text-xs text-muted-foreground">
                  <span>{searchTerm.trim() ? 'No se encontraron identidades' : 'No hay opciones disponibles'}</span>
                  {!searchTerm.trim() && !disabled && (
                    <>
                      <span aria-hidden="true" className="opacity-50">·</span>
                      <EmptyEntityCreateLink action="person" shortLabel />
                    </>
                  )}
                </div>
              )}
            </InfiniteScrollListBox>
          </InfiniteSelectMenu>
        </InfiniteSelectPortal>
      )}
    </InfiniteSelectRoot>
  );
}

export default PersonSelect;
