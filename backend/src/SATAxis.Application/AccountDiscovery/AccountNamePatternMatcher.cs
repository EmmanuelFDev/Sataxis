using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace SATAxis.Application.AccountDiscovery;

/// <summary>
/// Motor compartido. En producción sólo se invoca dentro del proceso aislado;
/// un error o timeout se propaga, nunca se convierte en una falta de coincidencia.
/// </summary>
public sealed class AccountNamePatternMatcher
{
    private readonly AccountNamePattern _pattern;
    private readonly Regex? _sharedRegex;
    private readonly TimeSpan _timeout;
    private readonly RegexOptions _options;

    public AccountNamePatternMatcher(AccountNamePattern pattern, TimeSpan timeout)
    {
        _pattern = pattern;
        _timeout = timeout;
        _options = RegexOptions.CultureInvariant | (pattern.CaseSensitive ? RegexOptions.None : RegexOptions.IgnoreCase);
        if (pattern.Parts.Count == 0 || pattern.Parts.Count > AccountNamePolicyTemplate.MaximumExpressionLength
            || pattern.Parts.Any(p => p.Value is null || p.Value.Length > AccountNamePolicyTemplate.MaximumExpressionLength
                || p.Kind is not ("Literal" or "Regex" or "One" or "Many")))
            throw new AccountNamePolicyException("El patrón de nombres no es válido.");
        // Cada Regex es una expresión .NET completa: no puede cerrar los grupos de la plantilla.
        foreach (var fragment in pattern.Parts.Where(p => p.Kind == "Regex"))
            _ = new Regex(fragment.Value, _options, _timeout);
        if (!pattern.Parts.Any(p => p.Kind == "One")) _sharedRegex = BuildRegex(null);
    }

    public bool IsMatch(string accountName)
    {
        if (string.IsNullOrEmpty(accountName) || accountName.Length > AccountNamePolicyTemplate.MaximumValueLength)
            throw new AccountNamePolicyException("El nombre externo está vacío o supera la longitud admitida.");
        var comparableName = WithoutAccents(accountName);
        var match = (_sharedRegex ?? BuildRegex(comparableName)).Match(comparableName);
        return match.Success && match.Index == 0 && match.Length == comparableName.Length;
    }

    private Regex BuildRegex(string? accountName)
    {
        var pattern = new StringBuilder("\\A(?:");
        foreach (var part in _pattern.Parts)
        {
            pattern.Append(part.Kind switch
            {
                "Literal" => Regex.Escape(WithoutAccents(part.Value)),
                "Many" => "[\\s\\S]*",
                "One" => GraphemePattern(accountName!),
                "Regex" => "(?:" + WithoutAccents(part.Value) + (EndsInExtendedComment(part.Value) ? "\n" : "") + ")",
                _ => throw new AccountNamePolicyException("El tipo de patrón no está admitido.")
            });
        }
        pattern.Append(")\\z");
        return new Regex(pattern.ToString(), _options, _timeout);
    }

    private static string WithoutAccents(string value)
    {
        var result = new StringBuilder(value.Length);
        Rune precedingLetter = default;
        foreach (var rune in value.Normalize(NormalizationForm.FormD).EnumerateRunes())
        {
            if (Rune.GetUnicodeCategory(rune) != UnicodeCategory.NonSpacingMark)
            {
                precedingLetter = rune;
                result.Append(rune);
            }
            else if (rune.Value == 0x0303 && precedingLetter.Value is 'n' or 'N')
            {
                // Ñ es una letra distinta de N. Los acentos de vocales sí se ignoran.
                result.Append(rune);
            }
        }
        return result.ToString().Normalize(NormalizationForm.FormC);
    }

    // Los límites provienen del nombre original, sin normalizarlo ni reemplazarlo.
    // Las Regex nativas conservan su propia semántica UTF-16; sólo ? usa elementos de texto.
    private static string GraphemePattern(string name)
    {
        var starts = StringInfo.ParseCombiningCharacters(name);
        var result = new StringBuilder("(?:");
        for (var i = 0; i < starts.Length; i++)
        {
            if (i > 0) result.Append('|');
            var length = (i + 1 < starts.Length ? starts[i + 1] : name.Length) - starts[i];
            result.Append("(?<=\\A[\\s\\S]{").Append(starts[i]).Append("})[\\s\\S]{").Append(length).Append('}');
        }
        return result.Append(')').ToString();
    }

    // Un comentario # de (?x) válido al final del fragmento no debe consumir
    // el cierre que agrega la plantilla. No se cambia ningún operador de Regex.
    private static bool EndsInExtendedComment(string value)
    {
        var extended = false;
        var stack = new Stack<bool>();
        var inClass = false;
        var classStart = -1;
        var classDepth = 0;
        var inComment = false;
        for (var i = 0; i < value.Length; i++)
        {
            var c = value[i];
            if (inComment) { if (c == '\n') inComment = false; continue; }
            if (c == '\\') { i++; continue; }
            if (inClass)
            {
                if (c == '[' && i > 0 && value[i - 1] == '-') { classDepth++; classStart = i; }
                else if (c == ']' && i > classStart + 1 && !(i == classStart + 2 && value[classStart + 1] == '^'))
                { if (classDepth == 0) inClass = false; else classDepth--; }
                continue;
            }
            if (c == '[') { inClass = true; classStart = i; continue; }
            if (extended && c == '#') { inComment = true; continue; }
            if (c == ')') { if (stack.TryPop(out var previous)) extended = previous; continue; }
            if (c != '(') continue;
            if (i + 2 < value.Length && value[i + 1] == '?' && value[i + 2] == '#')
            {
                var end = value.IndexOf(')', i + 3);
                if (end < 0) return false;
                i = end; continue;
            }
            var j = i + 2;
            var next = extended; var enabled = true; var hasOptions = false;
            if (i + 1 < value.Length && value[i + 1] == '?')
            {
                while (j < value.Length && "imnsx-".Contains(value[j]))
                {
                    hasOptions = true;
                    if (value[j] == '-') enabled = false;
                    else if (value[j] == 'x') next = enabled;
                    j++;
                }
            }
            if (hasOptions && j < value.Length && value[j] == ')') { extended = next; i = j; }
            else
            {
                stack.Push(extended);
                if (hasOptions && j < value.Length && value[j] == ':') { extended = next; i = j; }
            }
        }
        return inComment;
    }
}
