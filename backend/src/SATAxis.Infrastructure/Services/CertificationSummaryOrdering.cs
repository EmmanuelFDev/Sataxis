using System.Globalization;
using System.Text;

namespace SATAxis.Infrastructure.Services;

internal static class CertificationSummaryOrdering
{
    private static readonly CompareInfo Spanish = CultureInfo.GetCultureInfo("es-AR").CompareInfo;

    internal static byte[] OrdinalIgnoreCaseKey(string value)
    {
        var upper = value.ToUpperInvariant();
        var bytes = new byte[upper.Length * 2];
        for (var index = 0; index < upper.Length; index++)
        {
            bytes[index * 2] = (byte)(upper[index] >> 8);
            bytes[index * 2 + 1] = (byte)upper[index];
        }
        return bytes;
    }

    // Clave lingüística con números naturales: «Área 2» precede a «Área 10».
    // La longitud decimal fija permite ordenar en SQL sin un comparador en memoria.
    internal static byte[] LabelKey(string value)
    {
        var expanded = new StringBuilder(value.Length);
        var digits = new StringBuilder();
        void FinishNumber()
        {
            if (digits.Length == 0) return;
            var number = digits.ToString().TrimStart('0');
            if (number.Length == 0) number = "0";
            expanded.Append(number.Length.ToString("D10", CultureInfo.InvariantCulture)).Append(number);
            digits.Clear();
        }
        foreach (var rune in value.EnumerateRunes())
        {
            if (Rune.IsDigit(rune)) digits.Append((char)('0' + (int)Rune.GetNumericValue(rune)));
            else { FinishNumber(); expanded.Append(rune.ToString()); }
        }
        FinishNumber();
        return Spanish.GetSortKey(expanded.ToString(), CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace).KeyData;
    }
}
