import type { ReactNode } from 'react';

// Adaptador de impresión: DataGrid virtualiza filas y no puede paginarse en papel.
// Tabla semántica completa, con encabezados repetidos y sin recortar texto.
// Chromium falla al paginar una única tabla con miles de filas. Dividir su estructura
// conserva el contenido y deja que el navegador repita los encabezados en cada hoja.
const MAX_TABLE_ROWS = 200;

export function PrintTable({ headers, rows, label, widths }: { headers: string[]; rows: ReactNode[][]; label: string; widths?: number[] }) {
  if (!rows.length) return <p className="pdf-empty">Sin registros en esta sección.</p>;
  return <>{Array.from({ length: Math.ceil(rows.length / MAX_TABLE_ROWS) }, (_, block) =>
    <table key={block} aria-label={label}>
      {widths && <colgroup>{widths.map((width, index) => <col key={index} style={{ width: `${width}%` }} />)}</colgroup>}
      <thead><tr>{headers.map(header => <th key={header}>{header}</th>)}</tr></thead>
      <tbody>{rows.slice(block * MAX_TABLE_ROWS, (block + 1) * MAX_TABLE_ROWS).map((cells, index) =>
        <tr key={index}>{cells.map((cell, column) => <td key={column}>{cell}</td>)}</tr>)}</tbody>
    </table>)}</>;
}
