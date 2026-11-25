using System.Globalization;

namespace Thambi.Core.Drawing;

/// <summary>
/// A formula such as "sin(x)*cos(y) + x^2/4", parsed once into a tree and evaluated by walking it.
/// Only numbers, x, y, pi, e, + - * / ^ and a fixed list of functions exist: there is no way to
/// reach anything else from the model's text.
/// </summary>
public sealed class Formula
{
    private abstract record Node;
    private sealed record Number(double Value) : Node;
    private sealed record Variable(bool IsX) : Node;
    private sealed record Negate(Node Inner) : Node;
    private sealed record Binary(char Operation, Node Left, Node Right) : Node;
    private sealed record Function(string Name, Node Inner) : Node;

    private static readonly HashSet<string> FunctionNames =
        ["sin", "cos", "tan", "exp", "ln", "log", "sqrt", "abs", "asin", "acos", "atan", "sinh", "cosh", "tanh"];

    private readonly Node _root;

    private Formula(Node root) => _root = root;

    public static Formula? Parse(string text)
    {
        if (text.Length > 400) return null;
        var parser = new Parser(text);
        var node = parser.Expression();
        return node is not null && parser.IsAtEnd && parser.NodeCount <= 200 ? new Formula(node) : null;
    }

    /// <summary>Null where the formula has no real value (division by zero, square root of a negative).</summary>
    public double? Value(double x, double y = 0)
    {
        var result = Evaluate(_root, x, y);
        return double.IsFinite(result) ? result : null;
    }

    private static double Evaluate(Node node, double x, double y)
    {
        switch (node)
        {
            case Number number: return number.Value;
            case Variable variable: return variable.IsX ? x : y;
            case Negate negate: return -Evaluate(negate.Inner, x, y);
            case Binary binary:
                double left = Evaluate(binary.Left, x, y), right = Evaluate(binary.Right, x, y);
                return binary.Operation switch
                {
                    '+' => left + right,
                    '-' => left - right,
                    '*' => left * right,
                    '/' => right == 0 ? double.NaN : left / right,
                    _ => Math.Pow(left, right),
                };
            case Function function:
                var value = Evaluate(function.Inner, x, y);
                return function.Name switch
                {
                    "sin" => Math.Sin(value),
                    "cos" => Math.Cos(value),
                    "tan" => Math.Tan(value),
                    "exp" => Math.Exp(value),
                    "ln" => value > 0 ? Math.Log(value) : double.NaN,
                    "log" => value > 0 ? Math.Log10(value) : double.NaN,
                    "sqrt" => value >= 0 ? Math.Sqrt(value) : double.NaN,
                    "abs" => Math.Abs(value),
                    "asin" => Math.Asin(value),
                    "acos" => Math.Acos(value),
                    "atan" => Math.Atan(value),
                    "sinh" => Math.Sinh(value),
                    "cosh" => Math.Cosh(value),
                    _ => Math.Tanh(value),
                };
            default: return double.NaN;
        }
    }

    /// <summary>expression = term (+|- term)*, term = factor (*|/ factor)*, factor = unary (^ factor)?, with "2x" read as multiplication.</summary>
    private sealed class Parser
    {
        private readonly string _text;
        private int _position;

        public Parser(string text) => _text = new string(text.ToLowerInvariant()
            .Replace("×", "*").Replace("÷", "/").Replace("−", "-").Replace("π", "pi").Replace("**", "^")
            .Where(c => !char.IsWhiteSpace(c)).ToArray());

        public int NodeCount { get; private set; }
        public bool IsAtEnd => _position >= _text.Length;
        private char Current => _position < _text.Length ? _text[_position] : '\0';

        public Node? Expression()
        {
            if (Term() is not { } left) return null;
            while (Current is '+' or '-')
            {
                var operation = _text[_position++];
                if (Term() is not { } right) return null;
                left = new Binary(operation, left, right);
                NodeCount++;
            }
            return left;
        }

        private Node? Term()
        {
            if (Factor() is not { } left) return null;
            while (true)
            {
                char operation;
                if (Current is '*' or '/') operation = _text[_position++];
                else if (char.IsLetter(Current) || Current == '(') operation = '*'; // "2x", "3(x+1)"
                else return left;
                if (Factor() is not { } right) return null;
                left = new Binary(operation, left, right);
                NodeCount++;
            }
        }

        private Node? Factor()
        {
            if (Unary() is not { } power) return null;
            if (Current != '^') return power;
            _position++;
            if (Factor() is not { } exponent) return null;
            NodeCount++;
            return new Binary('^', power, exponent);
        }

        private Node? Unary()
        {
            if (++NodeCount > 400) return null;
            if (Current == '-')
            {
                _position++;
                return Factor() is { } inner ? new Negate(inner) : null;
            }
            if (Current == '+') _position++;
            return Primary();
        }

        private Node? Primary()
        {
            if (Current == '(')
            {
                _position++;
                if (Expression() is not { } inner || Current != ')') return null;
                _position++;
                return inner;
            }
            if (char.IsAsciiDigit(Current) || Current == '.')
            {
                var start = _position;
                while (char.IsAsciiDigit(Current) || Current == '.') _position++;
                return double.TryParse(_text[start.._position], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value) ? new Number(value) : null;
            }
            if (!char.IsLetter(Current)) return null;
            var nameStart = _position;
            while (char.IsLetter(Current)) _position++;
            var name = _text[nameStart.._position];
            if (FunctionNames.Contains(name))
            {
                if (Current != '(') return null;
                _position++;
                if (Expression() is not { } inner || Current != ')') return null;
                _position++;
                return new Function(name, inner);
            }
            return Product(name);
        }

        /// <summary>"x", "pi", and products of known names such as "xy".</summary>
        private static Node? Product(string name)
        {
            Node? result = null;
            while (name.Length > 0)
            {
                var (factor, length) = name switch
                {
                    _ when name.StartsWith("pi", StringComparison.Ordinal) => ((Node?)new Number(Math.PI), 2),
                    _ when name[0] == 'x' => (new Variable(true), 1),
                    _ when name[0] == 'y' => (new Variable(false), 1),
                    _ when name[0] == 'e' => (new Number(Math.E), 1),
                    _ => (null, 0),
                };
                if (factor is null) return null;
                result = result is null ? factor : new Binary('*', result, factor);
                name = name[length..];
            }
            return result;
        }
    }
}
