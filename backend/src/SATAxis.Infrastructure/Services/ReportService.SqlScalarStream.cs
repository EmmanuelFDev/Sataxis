using System.Globalization;
using System.Runtime.CompilerServices;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ReportService
{
    // Las claves ya están filtradas y tienen un ordinal estable en el Snapshot.
    // Acotar la unión evita ordenar todas las celdas anchas de la exportación en SQL.
    // El lector procesa una fila por vez; no forma un array con esta ventana.
    private async IAsyncEnumerable<Dictionary<string,string>> ReadScalarProjectionWindowsAsync(SqlProjectionSelection selection,
        IReadOnlyList<string> columns,[EnumeratorCancellation] CancellationToken ct)
    {
        const int size=512;
        const string cursorParameter="@reportStreamCursor";
        const string sizeParameter="@reportStreamSize";
        if(selection.Parameters.ContainsKey(cursorParameter) || selection.Parameters.ContainsKey(sizeParameter))
            throw new InvalidOperationException("Los parámetros de recorrido del reporte ya están ocupados.");
        var ordinal=selection.ExportOrdinalColumn!;
        var sqlOrdinal=ReportSqlName(ordinal);
        var readColumns=columns.Concat([ordinal]).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        long cursor=0;
        while(true)
        {
            var parameters=selection.Parameters.ToDictionary(x=>x.Key,x=>x.Value);
            parameters[cursorParameter]=cursor; parameters[sizeParameter]=size;
            var window=selection with {
                ExportOrdinalColumn=null,
                Source=selection.Source with { Query="SELECT * FROM ("+selection.Source.Query+") ranged WHERE "+sqlOrdinal
                    +">"+cursorParameter+" AND "+sqlOrdinal+"<="+cursorParameter+"+"+sizeParameter },
                Parameters=parameters
            };
            var last=cursor;
            await foreach(var row in ReadProjectionRowsAsync(window,readColumns,ct))
            {
                last=long.Parse(row[ordinal],CultureInfo.InvariantCulture);
                yield return row;
            }
            if(last==cursor) yield break;
            cursor=last;
        }
    }
}
