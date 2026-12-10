import { useMemo, type ReactNode } from "react";
import { ChevronLeft, ChevronRight, ChevronsLeft, ChevronsRight, MoreHorizontal } from "lucide-react";
import CustomSelect from "@/components/ui/selects/CustomSelect/CustomSelect";
import { UiTooltip } from "@/components/tooltip/tooltip";
import "./Pagination.css";

export interface PaginationProps {
  page: number;
  pageSize: number;
  total: number;
  loading?: boolean;
  itemLabel?: string;
  pageSizeOptions?: readonly number[];
  pageRange?: number;
  onPageChange: (page: number, pageSize: number) => void;
  /** Solo muestra las flechas de anterior/siguiente sin resumen ni selector de filas */
  minimal?: boolean;
  selectedCount?: number;
  additionalControls?: ReactNode;
}
type PaginationEntry = number | "ellipsis-start" | "ellipsis-end";

function paginationEntries(page: number, totalPages: number, pageRange: number): PaginationEntry[] {
  if (totalPages <= pageRange + 2) {
    return Array.from({ length: totalPages }, (_, index) => index + 1);
  }

  const radius = Math.max(1, Math.floor((pageRange - 1) / 2));
  const start = Math.max(2, Math.min(page - radius, totalPages - pageRange));
  const end = Math.min(totalPages - 1, start + pageRange - 1);
  const entries: PaginationEntry[] = [1];

  if (start > 2) entries.push("ellipsis-start");
  for (let value = start; value <= end; value += 1) entries.push(value);
  if (end < totalPages - 1) entries.push("ellipsis-end");
  entries.push(totalPages);

  return entries;
}

export function Pagination({
  page,
  pageSize,
  total,
  loading = false,
  itemLabel = "resultados",
  pageSizeOptions = [10, 20, 50, 100],
  pageRange = 3,
  onPageChange,
  minimal = false,
  selectedCount,
  additionalControls,
}: PaginationProps) {
  const totalPages = Math.max(1, Math.ceil(total / pageSize));
  const currentPage = Math.min(Math.max(page, 1), totalPages);
  const entries = paginationEntries(currentPage, totalPages, pageRange);
  const previousDisabled = loading || currentPage <= 1;
  const nextDisabled = loading || currentPage >= totalPages;
  const displayItemLabel = total === 1 && itemLabel === 'resultados' ? 'resultado' : itemLabel;

  const effectivePageSizeOptions = useMemo(() => {
    const list = Array.from(pageSizeOptions ?? [10, 20, 50, 100]);
    if (typeof pageSize === "number" && pageSize > 0 && !list.includes(pageSize)) {
      list.push(pageSize);
    }
    return list.sort((a, b) => a - b);
  }, [pageSizeOptions, pageSize]);

  return (
    <nav
      className={`sharedPagination w-full text-secondary-color flex justify-between min-h-[46px] ${minimal ? 'pt-1.5 px-0' : 'px-[5px] pb-2 pt-[0.4rem]'}`}
      role="navigation"
      aria-label="Paginación"
    >
      {!minimal && (
        <div>
          <div className="flex gap-2 shrink-0">
            <span className="sharedPaginationSummary px-0 hidden lg:flex" >
              {total} {displayItemLabel}
            </span>
            <span className="sharedPaginationSummary px-0 hidden lg:flex" >
              ·
            </span>
            {selectedCount !== undefined && selectedCount > 0 && (
              <>
                <span className="sharedPaginationSummary px-0 font-medium text-primary-color" >
                  {selectedCount} {selectedCount === 1 ? 'seleccionado' : 'seleccionados'}
                </span>
                <span className="sharedPaginationSummary px-0" >
                  ·
                </span>
              </>
            )}
            <span className="sharedPaginationSummary px-0 " >
              página {currentPage} de {totalPages}
            </span>
          </div>
        </div>
      )}

      <div className="flex gap-4 items-center">
        {additionalControls}
        {!minimal && (
          <div className="sharedPaginationPageSize px-0 flex items-center gap-2">
            <span className="hidden lg:flex">Registros por página</span>
            <CustomSelect
              name="pageSize"
              value={String(pageSize)}
              disabled={loading}
              className="max-h-[30px] min-w-[64px]"
              size="sm"
              options={effectivePageSizeOptions.map((option) => ({
                value: String(option),
                label: String(option),
              }))}
              onChange={(event) => onPageChange(1, Number(event.target.value))}
            />
          </div>
        )}

        <ul className="sharedPaginationContent">
          {!minimal && (
            <li>
              <UiTooltip text="Primera página" disabled={previousDisabled}>
                <button type="button" aria-label="Ir a la primera página" disabled={previousDisabled} onClick={() => onPageChange(1, pageSize)}>
                  <ChevronsLeft size={16} />
                </button>
              </UiTooltip>
            </li>
          )}
          <li>
            <UiTooltip text={previousDisabled ? "Primera página" : `Página anterior (${Math.max(1, (currentPage - 2) * pageSize + 1)}–${(currentPage - 1) * pageSize} de ${total})`}>
              <button type="button" aria-label="Ir a la página anterior" disabled={previousDisabled} onClick={() => onPageChange(currentPage - 1, pageSize)}>
                <ChevronLeft size={16} />
              </button>
            </UiTooltip>
          </li>

          {!minimal && entries.map((entry) => entry === "ellipsis-start" || entry === "ellipsis-end" ? (
            <li key={entry} className="sharedPaginationEllipsis" aria-hidden="true">
              <MoreHorizontal size={16} />
            </li>
          ) : (
            <li key={entry}>
              <button
                type="button"
                className={entry === currentPage ? "isSelected" : "isUnselected"}
                aria-current={entry === currentPage ? "page" : undefined}
                disabled={loading}
                onClick={() => onPageChange(entry, pageSize)}
              >
                {entry}
              </button>
            </li>
          ))}

          <li>
            <UiTooltip text={nextDisabled ? "Última página" : `Página siguiente (${currentPage * pageSize + 1}–${Math.min(total, (currentPage + 1) * pageSize)} de ${total})`}>
              <button type="button" aria-label="Ir a la página siguiente" disabled={nextDisabled} onClick={() => onPageChange(currentPage + 1, pageSize)}>
                <ChevronRight size={16} />
              </button>
            </UiTooltip>
          </li>
          {!minimal && (
            <li>
              <UiTooltip text="Última página" disabled={nextDisabled}>
                <button type="button" aria-label="Ir a la última página" disabled={nextDisabled} onClick={() => onPageChange(totalPages, pageSize)}>
                  <ChevronsRight size={16} />
                </button>
              </UiTooltip>
            </li>
          )}
        </ul>
      </div>
    </nav >
  );
}
