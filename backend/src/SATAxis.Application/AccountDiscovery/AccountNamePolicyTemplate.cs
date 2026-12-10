using System.Globalization;
using System.Text;

namespace SATAxis.Application.AccountDiscovery;

/// <summary>
/// Analiza la plantilla sin ejecutar Regex. La construcción y evaluación de Regex
/// se realizan exclusivamente en el proceso aislado.
/// </summary>
public sealed class AccountNamePolicyTemplate
{
    public const int MaximumExpressionLength = 8192;
    public const int MaximumValueLength = 4096;
    private const int MaximumDepth = 32;
    private static readonly HashSet<string> Variables = new(StringComparer.OrdinalIgnoreCase)
        { "EmployeeNumber", "FirstName", "LastName", "Email", "MainAccountName" };
    private readonly AccountNamePolicy _policy;
    private readonly IReadOnlyList<Node> _nodes;

    private AccountNamePolicyTemplate(AccountNamePolicy policy, IReadOnlyList<Node> nodes)
    {
        _policy = policy;
        _nodes = nodes;
        RequiredVariables = nodes.SelectMany(Dependencies).Distinct(StringComparer.Ordinal).ToArray();
        if (RequiredVariables.Count == 0)
            throw Error("La política debe utilizar al menos una variable de la Identidad.");
    }

    public IReadOnlyList<string> RequiredVariables { get; }

    public static AccountNamePolicyTemplate Parse(AccountNamePolicy policy)
    {
        ArgumentNullException.ThrowIfNull(policy);
        if (string.IsNullOrWhiteSpace(policy.Expression) || policy.Expression.Length > MaximumExpressionLength)
            throw Error($"La expresión debe contener entre 1 y {MaximumExpressionLength} caracteres.");
        var parser = new Parser(policy.Expression);
        return new AccountNamePolicyTemplate(policy, parser.ReadTemplate());
    }

    public AccountNamePattern Bind(IReadOnlyDictionary<string, string?> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        var inputs = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var variable in RequiredVariables)
        {
            if (!values.TryGetValue(variable, out var value) || string.IsNullOrWhiteSpace(value))
                throw Error($"Falta {variable} para evaluar la política de este Conector.");
            if (value.Length > MaximumValueLength)
                throw Error($"El valor de {variable} supera la longitud admitida.");
            inputs.Add(variable, value);
        }

        var parts = new List<AccountNamePatternPart>();
        var hasPersonalText = false;
        foreach (var node in _nodes)
        {
            var value = Evaluate(node, inputs);
            if (value.Number.HasValue)
                throw Error("La expresión debe producir texto; Len sólo puede usarse como argumento numérico.");
            if (value.Text.Length > MaximumExpressionLength)
                throw Error("El resultado de la expresión supera la longitud admitida.");
            if (Dependencies(node).Any() && !string.IsNullOrWhiteSpace(value.Text)) hasPersonalText = true;
            parts.Add(new AccountNamePatternPart(value.Kind, value.Text));
        }
        if (!hasPersonalText)
            throw Error("La expresión no aporta un valor de la Identidad; no se puede buscar sólo un prefijo o patrón genérico.");
        return new AccountNamePattern(parts, _policy.CaseSensitive, inputs);
    }

    /// <summary>Evalúa la plantilla para un alta lógica cuando todos los fragmentos son literales.</summary>
    public string BindLogicalAccountName(IReadOnlyDictionary<string, string?> values)
    {
        var parts = Bind(values).Parts;
        if (parts.Any(part => part.Kind != "Literal"))
            throw Error("La regla de nombres contiene comodines o Regex y no determina un único nombre de Cuenta.");
        if (parts.Sum(part => part.Value.Length) > 450)
            throw Error("El nombre obtenido supera los 450 caracteres admitidos.");
        var name = string.Concat(parts.Select(part => part.Value));
        if (name.Length == 0 || name.Trim() != name || name.Any(char.IsControl))
            throw Error("El nombre obtenido está vacío o contiene caracteres o espacios que el catálogo no conserva.");
        return name;
    }

    private static IEnumerable<string> Dependencies(Node node)
    {
        if (node.Kind == "Variable") yield return node.Text;
        foreach (var argument in node.Arguments)
            foreach (var variable in Dependencies(argument)) yield return variable;
    }

    private static Value Evaluate(Node node, IReadOnlyDictionary<string, string> inputs)
    {
        if (node.Kind == "Variable") return new("Literal", inputs[node.Text]);
        if (node.Kind == "Number") return new("Number", "", node.Number);
        if (node.Kind != "Function") return new(node.Kind, node.Text);
        var args = node.Arguments.Select(x => Evaluate(x, inputs)).ToArray();
        string Text(int index)
        {
            if (index >= args.Length || args[index].Kind != "Literal")
                throw Error($"{node.Text} requiere un argumento de texto en la posición {index + 1}.");
            return args[index].Text;
        }
        int Number(int index)
        {
            if (index >= args.Length || args[index].Number is not int number || number < 0 || number > MaximumValueLength)
                throw Error($"{node.Text} requiere una longitud entera entre 0 y {MaximumValueLength}.");
            return number;
        }
        string Slice(bool right)
        {
            var text = Text(0).Normalize(NormalizationForm.FormC);
            var indices = StringInfo.ParseCombiningCharacters(text);
            var count = Math.Min(Number(1), indices.Length);
            return count == 0 ? "" : right ? text[indices[indices.Length - count]..]
                : count == indices.Length ? text : text[..indices[count]];
        }
        string Pad(bool left)
        {
            var text = Text(0).Normalize(NormalizationForm.FormC);
            var fill = Text(2).Normalize(NormalizationForm.FormC);
            if (StringInfo.ParseCombiningCharacters(fill).Length != 1)
                throw Error($"{node.Text} requiere un relleno de un solo carácter.");
            var count = Math.Max(0, Number(1) - StringInfo.ParseCombiningCharacters(text).Length);
            if ((long)count * fill.Length + text.Length > MaximumExpressionLength)
                throw Error("El resultado del relleno supera la longitud admitida.");
            var padding = string.Concat(Enumerable.Repeat(fill, count));
            return left ? padding + text : text + padding;
        }
        string Replace()
        {
            var text = Text(0); var search = Text(1); var replacement = Text(2);
            if (search.Length == 0) throw Error("Replace requiere un texto de búsqueda no vacío.");
            if ((long)text.Length * Math.Max(1, replacement.Length) > MaximumExpressionLength)
                throw Error("El resultado potencial de Replace supera la longitud admitida.");
            return text.Replace(search, replacement, StringComparison.Ordinal);
        }
        return node.Text.ToUpperInvariant() switch
        {
            "LEFT" => new("Literal", Slice(false)),
            "RIGHT" => new("Literal", Slice(true)),
            "PADLEFT" => new("Literal", Pad(true)),
            "PADRIGHT" => new("Literal", Pad(false)),
            "LOWER" => new("Literal", Text(0).ToLowerInvariant()),
            "UPPER" => new("Literal", Text(0).ToUpperInvariant()),
            "TRIM" => new("Literal", Text(0).Trim()),
            "REMOVEDIACRITICS" => new("Literal", RemoveDiacritics(Text(0))),
            "REPLACE" => new("Literal", Replace()),
            "LEN" => new("Number", "", StringInfo.ParseCombiningCharacters(Text(0).Normalize(NormalizationForm.FormC)).Length),
            "REGEX" => new("Regex", Text(0)),
            _ => throw Error($"La función {node.Text} no está admitida.")
        };
    }

    private static string RemoveDiacritics(string text)
    {
        var result = new StringBuilder();
        foreach (var rune in text.Normalize(NormalizationForm.FormD).EnumerateRunes())
            if (Rune.GetUnicodeCategory(rune) != UnicodeCategory.NonSpacingMark) result.Append(rune);
        return result.ToString().Normalize(NormalizationForm.FormC);
    }

    private static AccountNamePolicyException Error(string message) => new(message);
    private sealed record Value(string Kind, string Text, int? Number = null);
    private sealed record Node(string Kind, string Text, IReadOnlyList<Node> Arguments, int? Number = null);

    private sealed class Parser(string expression)
    {
        private int _position;
        public IReadOnlyList<Node> ReadTemplate()
        {
            var nodes = new List<Node>();
            var literal = new StringBuilder();
            void Flush()
            {
                if (literal.Length == 0) return;
                nodes.Add(new("Literal", literal.ToString(), [])); literal.Clear();
            }
            while (_position < expression.Length)
            {
                if (At("{{"))
                {
                    Flush(); _position += 2;
                    var node = ReadExpression(0); SkipSpace();
                    if (!At("}}")) throw Error("Se esperaba }} al cerrar la expresión.");
                    _position += 2;
                    if (node.Kind == "Number" || node.Text.Equals("Len", StringComparison.OrdinalIgnoreCase) && node.Kind == "Function")
                        throw Error("La expresión debe producir texto; Len sólo puede usarse como argumento numérico.");
                    nodes.Add(node);
                }
                else if (At("}}")) throw Error("Se encontró }} sin una expresión abierta.");
                else if (expression[_position] is '*' or '?')
                {
                    Flush(); nodes.Add(new(expression[_position++] == '*' ? "Many" : "One", "", []));
                }
                else if (expression[_position] == '\\' && _position + 1 < expression.Length
                    && expression[_position + 1] is '*' or '?' or '\\')
                {
                    _position++; literal.Append(expression[_position++]);
                }
                else literal.Append(expression[_position++]);
            }
            Flush(); return nodes;
        }

        private Node ReadExpression(int depth)
        {
            if (depth > MaximumDepth) throw Error("La expresión supera la profundidad de funciones admitida.");
            SkipSpace();
            if (_position >= expression.Length) throw Error("La expresión está incompleta.");
            if (expression[_position] == '"') return new("Literal", ReadString(), []);
            if (char.IsAsciiDigit(expression[_position]))
            {
                var start = _position;
                while (_position < expression.Length && char.IsAsciiDigit(expression[_position])) _position++;
                if (!int.TryParse(expression[start.._position], NumberStyles.None, CultureInfo.InvariantCulture, out var number)
                    || number > MaximumValueLength) throw Error("La longitud numérica supera el máximo admitido.");
                return new("Number", "", [], number);
            }
            var identifierStart = _position;
            while (_position < expression.Length && char.IsAsciiLetter(expression[_position])) _position++;
            if (_position == identifierStart) throw Error("Variable o función inválida. Los comodines * y ? se escriben fuera de {{...}}.");
            var name = expression[identifierStart.._position]; SkipSpace();
            if (!At("("))
            {
                if (!Variables.TryGetValue(name, out var canonicalName)) throw Error($"La variable {name} no está admitida.");
                return new("Variable", canonicalName, []);
            }
            _position++; SkipSpace();
            var args = new List<Node>();
            if (!At(")"))
            {
                while (true)
                {
                    args.Add(ReadExpression(depth + 1)); SkipSpace();
                    if (!At(",")) break;
                    _position++;
                }
            }
            if (!At(")")) throw Error($"Falta cerrar los argumentos de {name}.");
            _position++;
            var arity = name.ToUpperInvariant() switch
            {
                "LEFT" or "RIGHT" => 2,
                "PADLEFT" or "PADRIGHT" or "REPLACE" => 3,
                "LOWER" or "UPPER" or "TRIM" or "REMOVEDIACRITICS" or "LEN" or "REGEX" => 1,
                _ => throw Error($"La función {name} no está admitida.")
            };
            if (args.Count != arity) throw Error($"{name} requiere {arity} argumentos.");
            if (name.Equals("Regex", StringComparison.OrdinalIgnoreCase) && args[0].Kind != "Literal")
                throw Error("Regex requiere un patrón literal entre comillas; los datos de Identidad se insertan fuera de Regex.");
            return new("Function", name, args);
        }

        private string ReadString()
        {
            _position++; var text = new StringBuilder();
            while (_position < expression.Length)
            {
                var c = expression[_position++];
                if (c == '"') return text.ToString();
                if (c == '\\' && _position < expression.Length && expression[_position] is '"' or '\\')
                    c = expression[_position++];
                text.Append(c);
            }
            throw Error("Falta cerrar las comillas del texto.");
        }
        private void SkipSpace() { while (_position < expression.Length && char.IsWhiteSpace(expression[_position])) _position++; }
        private bool At(string value) => expression.AsSpan(_position).StartsWith(value, StringComparison.Ordinal);
    }
}
