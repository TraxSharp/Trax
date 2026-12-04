using System.Text;

namespace Trax.Docs.Tests.Infrastructure;

/// <summary>
/// The declarations in a piece of C#, each in a normalised form: a <c>## Signature</c> fence on a
/// page and a public API baseline (<c>*.received.txt</c>) read the same way, so a member the page
/// shows can be compared with the one the package ships.
///
/// <para>The reading is line based and conservative: it knows the shapes a signature fence and
/// the baseline generator write (types, methods, constructors, operators, properties, fields,
/// events, delegates, one declaration per logical line), and it skips everything else (enum
/// values, method bodies, statements). The normal form drops what the two sources write
/// differently and keeps what a caller depends on: <c>global::</c>, namespace qualifiers,
/// attributes, comments, <c>public</c>, tuple element names and whitespace go; modifiers, return
/// and parameter types, nullable annotations, parameter names and modifiers, default values,
/// type parameters, constraints and accessors stay. A <c>record</c> is a <c>class</c> (the
/// baseline writes it so), and a type's base list is compared as a subset, since a page may
/// leave a base out but may not invent one.</para>
/// </summary>
internal static partial class Signatures
{
    /// <summary>
    /// What a declaration is, by name and owner, and its normal form. <see cref="Owner"/> is the
    /// simple name of the enclosing type, or <see langword="null"/> where the fence shows the
    /// member on its own. <see cref="Bases"/> is a type's base list; a member has none.
    /// </summary>
    internal sealed record Declaration(
        string? Owner,
        string Name,
        bool IsType,
        string Normal,
        IReadOnlyList<string> Bases,
        int Line,
        string Text
    );

    private enum ScopeKind
    {
        Namespace = 1,
        Type = 2,
        Body = 3,
        Enum = 4,
    }

    private sealed record Scope(ScopeKind Kind, string? Name);

    private static readonly HashSet<string> Modifiers = new(StringComparer.Ordinal)
    {
        "abstract",
        "async",
        "const",
        "event",
        "explicit",
        "extern",
        "file",
        "implicit",
        "internal",
        "new",
        "override",
        "partial",
        "private",
        "protected",
        "public",
        "readonly",
        "required",
        "sealed",
        "static",
        "unsafe",
        "virtual",
        "volatile",
    };

    /// <summary>Modifiers the comparison ignores: every shown member is public, and the rest do not change how it is called.</summary>
    private static readonly HashSet<string> IgnoredModifiers = new(StringComparer.Ordinal)
    {
        "async",
        "extern",
        "new",
        "partial",
        "public",
        "unsafe",
    };

    private static readonly HashSet<string> ParameterModifiers = new(StringComparer.Ordinal)
    {
        "in",
        "out",
        "params",
        "readonly",
        "ref",
        "scoped",
        "this",
    };

    private static readonly Dictionary<string, string> Aliases = new(StringComparer.Ordinal)
    {
        ["Boolean"] = "bool",
        ["Byte"] = "byte",
        ["Char"] = "char",
        ["Decimal"] = "decimal",
        ["Double"] = "double",
        ["Int16"] = "short",
        ["Int32"] = "int",
        ["Int64"] = "long",
        ["Object"] = "object",
        ["Single"] = "float",
        ["String"] = "string",
        ["Void"] = "void",
    };

    [GeneratedRegex(
        @"""(?:[^""\\]|\\.)*""|'(?:[^'\\]|\\.)'",
        RegexOptions.None,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex Literal { get; }

    // An attribute: `[` then a name (or `return:`), with one level of nested brackets for
    // `new string[] { ... }` arguments. An array rank (`[]`, `[,]`) does not start with a letter.
    [GeneratedRegex(
        @"\[\s*(?:return\s*:\s*)?[A-Za-z_][^\[\]]*(?:\[[^\[\]]*\][^\[\]]*)*\]",
        RegexOptions.None,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex Attribute { get; }

    [GeneratedRegex(
        @"\b(?:[A-Za-z_]\w*\.)+(?=[A-Za-z_])",
        RegexOptions.None,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex Qualifier { get; }

    [GeneratedRegex(@"\s+", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Whitespace { get; }

    [GeneratedRegex(
        @"^(?<mods>(?:[a-z]+\s+)*?)(?<kind>class|interface|struct|enum|record(?:\s+(?:struct|class))?)\s+(?<name>[A-Za-z_]\w*)(?<rest>.*)$",
        RegexOptions.None,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex TypeHead { get; }

    [GeneratedRegex(
        @"\boperator\s*(?<op>[^\s\w(]+|true|false)\s*$",
        RegexOptions.None,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex SymbolOperator { get; }

    [GeneratedRegex(
        @"(?<name>[A-Za-z_]\w*)\s*$",
        RegexOptions.None,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex TrailingName { get; }

    [GeneratedRegex(
        @"^-?[0-9]+(?:\.[0-9]+)?[dDfFmM]?$",
        RegexOptions.None,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex NumberLiteral { get; }

    [GeneratedRegex(@"\bdefault\s*\([^()]*\)", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex DefaultOfType { get; }

    /// <summary>The declarations in <paramref name="code"/>, with the 1-based line each starts on.</summary>
    public static List<Declaration> Read(string code)
    {
        var declarations = new List<Declaration>();
        var scopes = new Stack<Scope>();
        Scope? pending = null;

        foreach (var (line, statement) in Statements(code))
        {
            var masked = Mask(statement);
            var brace = TopLevelIndex(masked, '{');
            var head = (brace < 0 ? statement : statement[..brace]).Trim();

            if (head.Length == 0 || statement.All(c => c is '{' or '}' or ';' or ' '))
            {
                foreach (var c in masked)
                {
                    if (c == '{')
                        scopes.Push(pending ?? new Scope(ScopeKind.Body, Name: null));
                    else if (c == '}' && scopes.Count > 0)
                        scopes.Pop();
                    pending = null;
                }
                continue;
            }

            var inside = scopes.Count > 0 ? scopes.Peek().Kind : ScopeKind.Namespace;
            var block = brace < 0 ? null : Block(statement, masked, brace);
            pending = null;
            if (inside is ScopeKind.Enum && EnumValue(head, scopes.Peek().Name, line) is { } value)
                declarations.Add(value);
            if (inside is ScopeKind.Body or ScopeKind.Enum)
            {
                if (block is { Closed: false })
                    scopes.Push(new Scope(ScopeKind.Body, Name: null));
                continue;
            }

            var scope = Declare(head, block?.Content, line, Owner(scopes), declarations);
            if (block is null)
                pending = scope;
            else if (!block.Closed)
                scopes.Push(scope);
        }

        return declarations;
    }

    /// <summary>The prefix of an enum value's <see cref="Declaration.Normal"/>, which holds the value.</summary>
    public const string EnumValuePrefix = "enum value ";

    /// <summary>An enum member with an explicit value (<c>Name = 2,</c>), as the baseline writes every one.</summary>
    private static Declaration? EnumValue(string head, string? owner, int line)
    {
        var parts = Clean(head).TrimEnd(',').Split('=', 2, StringSplitOptions.TrimEntries);
        return parts.Length == 2 && TrailingName.Match(parts[0]) is { Success: true, Index: 0 } name
            ? new Declaration(
                owner,
                name.Groups["name"].Value,
                IsType: false,
                EnumValuePrefix + parts[1],
                [],
                line,
                head
            )
            : null;
    }

    [GeneratedRegex(@"\((?<arguments>.*)\)\s*$", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex BaseArguments { get; }

    /// <summary>
    /// Whether the shown declaration is the shipped one: the same normal form, and for a type,
    /// every base it shows is one the shipped type has.
    /// </summary>
    public static bool Matches(Declaration shown, Declaration shipped) =>
        string.Equals(shown.Normal, shipped.Normal, StringComparison.Ordinal)
        && shown.Bases.All(b => shipped.Bases.Contains(b, StringComparer.Ordinal));

    /// <summary>A declaration's normal form with its bases, as the failure message shows it.</summary>
    public static string Describe(Declaration declaration) =>
        declaration.Bases.Count == 0
            ? declaration.Normal
            : $"{declaration.Normal} : {string.Join(", ", declaration.Bases)}";

    private sealed record BraceBlock(string Content, bool Closed);

    private static string? Owner(Stack<Scope> scopes) =>
        scopes.FirstOrDefault(s => s.Kind == ScopeKind.Type)?.Name;

    /// <summary>
    /// Reads one declaration head (and its accessor block, when it has one), adds what it
    /// declares, and returns the scope a following <c>{</c> opens.
    /// </summary>
    private static Scope Declare(
        string head,
        string? block,
        int line,
        string? owner,
        List<Declaration> declarations
    )
    {
        var body = new Scope(ScopeKind.Body, Name: null);
        if (head.StartsWith("namespace ", StringComparison.Ordinal))
            return new Scope(ScopeKind.Namespace, Name: null);
        if (
            head.StartsWith("using ", StringComparison.Ordinal)
            || head.Contains("...", StringComparison.Ordinal)
            || head.Contains('…', StringComparison.Ordinal)
            || head.Contains("this[", StringComparison.Ordinal)
        )
            return body;

        var clean = Clean(head);
        if (clean.Length == 0)
            return body;

        if (
            TypeHead.Match(clean) is { Success: true } type
            && AreModifiers(type.Groups["mods"].Value)
        )
            return DeclareType(type, line, owner, head, declarations);

        if (Member(clean, block, owner, line, head) is { } member)
            declarations.Add(member);
        return body;
    }

    private static bool AreModifiers(string words) =>
        words.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(w => Modifiers.Contains(w));

    private static Scope DeclareType(
        Match type,
        int line,
        string? owner,
        string text,
        List<Declaration> declarations
    )
    {
        var name = type.Groups["name"].Value;
        var kind = type.Groups["kind"].Value switch
        {
            "record" or "record class" => "class",
            "record struct" => "struct",
            var k => k,
        };
        var rest = type.Groups["rest"].Value.Trim();
        var (beforeWhere, constraints) = SplitConstraints(rest);

        var typeParameters = "";
        if (beforeWhere.StartsWith('<') && Close(beforeWhere, 0, '<', '>') is var end and > 0)
        {
            typeParameters = Type(beforeWhere[..(end + 1)]);
            beforeWhere = beforeWhere[(end + 1)..].Trim();
        }

        string? primary = null;
        if (beforeWhere.StartsWith('(') && Close(beforeWhere, 0, '(', ')') is var pend and > 0)
        {
            primary = beforeWhere[1..pend];
            beforeWhere = beforeWhere[(pend + 1)..].Trim();
        }

        var bases = Bases(beforeWhere);
        var mods = type.Groups["mods"].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var normal = Join(
            Mods(type.Groups["mods"].Value),
            kind,
            name + typeParameters,
            constraints
        );
        declarations.Add(new Declaration(owner, name, IsType: true, normal, bases, line, text));
        if (primary is not null)
            declarations.Add(
                new Declaration(
                    name,
                    name,
                    IsType: false,
                    // The constructor an abstract record's parameter list declares is protected.
                    Join(
                        mods.Contains("abstract", StringComparer.Ordinal) ? "protected" : "",
                        name + "(" + Parameters(primary) + ")"
                    ),
                    [],
                    line,
                    text
                )
            );

        return new Scope(
            string.Equals(kind, "enum", StringComparison.Ordinal) ? ScopeKind.Enum : ScopeKind.Type,
            name
        );
    }

    /// <summary>The base list after a type's name (<c>: A, B(x)</c>), each base without its constructor arguments.</summary>
    private static List<string> Bases(string text) =>
        text.StartsWith(':')
            ? SplitTopLevel(text[1..], ',')
                .Select(b => Type(BaseArguments.Replace(b, "")))
                .Where(b => b.Length > 0)
                .ToList()
            : [];

    /// <summary>A member: a method, constructor, operator or delegate (by its parameter list), a property (by its accessors) or a field.</summary>
    private static Declaration? Member(
        string clean,
        string? block,
        string? owner,
        int line,
        string text
    )
    {
        var (beforeWhere, constraints) = SplitConstraints(clean);
        var arrow = TopLevelArrow(beforeWhere);
        if (arrow >= 0)
        {
            // An expression body: a method's is dropped, a property's is a getter.
            var signature = beforeWhere[..arrow].Trim();
            if (signature.EndsWith(')'))
                beforeWhere = signature;
            else
                return Property(signature, "get;", owner, line, text);
        }

        if (
            beforeWhere.EndsWith(')')
            && Open(beforeWhere, beforeWhere.Length - 1) is var open and > 0
        )
            return Method(beforeWhere, open, constraints, owner, line, text);

        if (block is not null)
            return Property(beforeWhere, block, owner, line, text);

        return Field(beforeWhere, owner, line, text);
    }

    private static Declaration? Method(
        string signature,
        int open,
        string constraints,
        string? owner,
        int line,
        string text
    )
    {
        var parameters = Parameters(signature[(open + 1)..^1]);
        var before = signature[..open].TrimEnd();

        string name;
        string returns;
        string prefix;
        if (SymbolOperator.Match(before) is { Success: true } op)
        {
            name = "operator " + op.Groups["op"].Value;
            (prefix, returns) = SplitModifiers(before[..op.Index]);
        }
        else
        {
            var typeParameters = "";
            if (before.EndsWith('>') && Open(before, before.Length - 1, '<', '>') is var lt and > 0)
            {
                typeParameters = before[lt..];
                before = before[..lt].TrimEnd();
            }
            if (TrailingName.Match(before) is not { Success: true } trailing)
                return null;

            var leading = before[..trailing.Index].TrimEnd();
            (prefix, returns) = SplitModifiers(leading);
            // A conversion operator (`implicit operator Target(Source s)`): the baseline
            // generator leaves them out, so there is nothing to compare one with.
            if (
                returns.EndsWith("operator", StringComparison.Ordinal)
                || prefix.EndsWith("operator", StringComparison.Ordinal)
            )
                return null;
            name = trailing.Groups["name"].Value + Type(typeParameters);
        }

        if (!IsTypeText(returns))
            return null;

        var isDelegate = prefix.Split(' ').Contains("delegate", StringComparer.Ordinal);
        var simple = name.Split('<')[0];
        if (
            returns.Length == 0
            && !isDelegate
            && !name.StartsWith("operator ", StringComparison.Ordinal)
            && !string.Equals(simple, owner, StringComparison.Ordinal)
        )
            return null;

        var normal = Join(
            Mods(prefix.Replace("delegate", "", StringComparison.Ordinal)),
            isDelegate ? "delegate" : "",
            Type(returns),
            $"{name}({parameters})",
            constraints
        );
        return new Declaration(owner, simple, IsType: isDelegate, normal, [], line, text);
    }

    private static Declaration? Property(
        string head,
        string block,
        string? owner,
        int line,
        string text
    )
    {
        if (TrailingName.Match(head) is not { Success: true } trailing)
            return null;
        var (prefix, type) = SplitModifiers(head[..trailing.Index].TrimEnd());
        if (type.Length == 0 || !IsTypeText(type))
            return null;

        var name = trailing.Groups["name"].Value;
        var normal = Join(Mods(prefix), Type(type), name, Accessors(block));
        return new Declaration(owner, name, IsType: false, normal, [], line, text);
    }

    private static Declaration? Field(string head, string? owner, int line, string text)
    {
        var equals = TopLevelAssignment(head);
        var left = (equals < 0 ? head : head[..equals]).TrimEnd();
        if (TrailingName.Match(left) is not { Success: true } trailing)
            return null;
        var (prefix, type) = SplitModifiers(left[..trailing.Index].TrimEnd());
        var mods = prefix.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (type.Length == 0 || mods.Length == 0 || !IsTypeText(type))
            return null;

        // A constant's value is part of its contract; another field's initialiser is not shown
        // by the baseline.
        var value =
            equals >= 0 && mods.Contains("const", StringComparer.Ordinal)
                ? "= " + Value(head[(equals + 1)..])
                : "";
        var name = trailing.Groups["name"].Value;
        return new Declaration(
            owner,
            name,
            IsType: false,
            Join(Mods(prefix), Type(type), name, value),
            [],
            line,
            text
        );
    }

    /// <summary>
    /// Whether the text before a member's name can be its return type (or nothing, for a
    /// constructor): not a call's receiver (<c>services.</c>), an assignment or a statement.
    /// </summary>
    private static bool IsTypeText(string text) =>
        text.Length == 0
        || (
            ReturnType.IsMatch(text)
            && !text.EndsWith('.')
            && !Statement.Contains(text.Split(' ')[0])
        );

    private static readonly HashSet<string> Statement = new(StringComparer.Ordinal)
    {
        "await",
        "else",
        "foreach",
        "if",
        "return",
        "throw",
        "using",
        "var",
        "yield",
    };

    [GeneratedRegex(
        @"^[A-Za-z_(][\w<>\[\]?,. ()]*$",
        RegexOptions.None,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex ReturnType { get; }

    /// <summary>Splits leading modifiers off a declaration's head, returning them and what follows (the type).</summary>
    private static (string Modifiers, string Remainder) SplitModifiers(string text)
    {
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var count = words
            .TakeWhile(w => Modifiers.Contains(w) || w is "delegate" or "operator")
            .Count();
        return (string.Join(' ', words.Take(count)), string.Join(' ', words.Skip(count)));
    }

    private static string Mods(string modifiers) =>
        string.Join(
            ' ',
            modifiers
                .Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Where(m => !IgnoredModifiers.Contains(m))
                .Order(StringComparer.Ordinal)
        );

    private static string Parameters(string list) =>
        string.Join(", ", SplitTopLevel(list, ',').Where(p => p.Length > 0).Select(Parameter));

    private static string Parameter(string parameter)
    {
        var equals = TopLevelAssignment(parameter);
        var left = (equals < 0 ? parameter : parameter[..equals]).Trim();
        var value = equals < 0 ? "" : " = " + Value(parameter[(equals + 1)..]);

        var words = left.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var count = words.TakeWhile(ParameterModifiers.Contains).Count();
        var mods = words.Take(count).ToList();
        var rest = string.Join(' ', words.Skip(count));
        if (TrailingName.Match(rest) is { Success: true } trailing && trailing.Index > 0)
            return Join([.. mods, Type(rest[..trailing.Index]), trailing.Groups["name"].Value])
                + value;
        return Join([.. mods, Type(rest)]) + value;
    }

    private static string Value(string value)
    {
        // `null` and `default` are the same default; the baseline writes `default` for a
        // nullable value type, where a page writes `null`.
        var v = DefaultOfType.Replace(Whitespace.Replace(value.Trim(), " "), "default");
        if (string.Equals(v, "null", StringComparison.Ordinal))
            return "default";

        // A number as the baseline writes it: `1.0`, `1d` and `1` are the same default.
        return
            NumberLiteral.IsMatch(v)
            && double.TryParse(
                v.TrimEnd('d', 'D', 'f', 'F', 'm', 'M'),
                System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture,
                out var number
            )
            ? number.ToString("R", System.Globalization.CultureInfo.InvariantCulture)
            : v;
    }

    private static readonly string[] AccessorWords = ["get", "set", "init", "add", "remove"];

    private static string Accessors(string block)
    {
        var accessors = block
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(a => a.Split("=>")[0].Trim())
            .Where(a =>
                !a.StartsWith("private ", StringComparison.Ordinal)
                && !a.StartsWith("internal ", StringComparison.Ordinal)
                && AccessorWords.Any(w => a.EndsWith(w, StringComparison.Ordinal))
            )
            .OrderBy(a => a.EndsWith("get", StringComparison.Ordinal) ? 0 : 1)
            .Select(a => a + ";");
        return "{ " + string.Join(' ', accessors) + " }";
    }

    /// <summary>
    /// A type as both sources can be compared on: no qualifiers, framework names as their C#
    /// keywords, tuples as <c>ValueTuple</c> without element names, no whitespace but after a
    /// comma.
    /// </summary>
    internal static string Type(string type)
    {
        var t = Whitespace.Replace(
            Qualifier.Replace(type.Replace("global::", "", StringComparison.Ordinal), ""),
            " "
        );
        t = Whitespace.Replace(Tuples(t.Trim()), "");
        t = TypeName.Replace(t, m => Aliases.GetValueOrDefault(m.Value, m.Value));
        return t.Replace(",", ", ", StringComparison.Ordinal);
    }

    [GeneratedRegex(@"\b[A-Z][A-Za-z0-9]*\b", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex TypeName { get; }

    /// <summary>Rewrites each tuple type <c>(A a, B b)</c> as <c>ValueTuple&lt;A, B&gt;</c>, innermost first.</summary>
    private static string Tuples(string type)
    {
        var open = type.LastIndexOf('(');
        while (open >= 0)
        {
            var close = Close(type, open);
            if (close < 0)
                return type;
            var elements = SplitTopLevel(type[(open + 1)..close], ',').Select(TupleElement);
            type =
                type[..open]
                + "ValueTuple<"
                + string.Join(", ", elements)
                + ">"
                + type[(close + 1)..];
            open = type.LastIndexOf('(');
        }
        return type;
    }

    /// <summary>A tuple element without its name: the type is everything before the last top-level space.</summary>
    private static string TupleElement(string element)
    {
        var masked = Mask(element);
        var depth = 0;
        var space = -1;
        for (var i = 0; i < masked.Length; i++)
        {
            depth += Depth(masked[i]);
            if (depth == 0 && masked[i] == ' ')
                space = i;
        }
        return space < 0 ? element : element[..space];
    }

    private static (string Before, string Constraints) SplitConstraints(string text)
    {
        var masked = Mask(text);
        var depth = 0;
        for (var i = 0; i < masked.Length; i++)
        {
            depth += Depth(masked[i]);
            if (depth == 0 && IsWordAt(masked, i, "where"))
            {
                var clauses = SplitWord(text[i..], "where").Select(c => "where " + Constraint(c));
                return (text[..i].Trim(), string.Join(' ', clauses));
            }
        }
        return (text.Trim(), "");
    }

    private static string Constraint(string clause)
    {
        var colon = clause.IndexOf(':', StringComparison.Ordinal);
        if (colon < 0)
            return Whitespace.Replace(clause.Trim(), " ");
        var parameter = clause[..colon].Trim();
        var constraints = SplitTopLevel(clause[(colon + 1)..], ',')
            .Select(c =>
                c.Trim() switch
                {
                    "new()" or "new ()" => "new()",
                    var other => Type(other),
                }
            );
        return $"{parameter} : {string.Join(", ", constraints)}";
    }

    private static IEnumerable<string> SplitWord(string text, string word)
    {
        var masked = Mask(text);
        var depth = 0;
        var start = -1;
        for (var i = 0; i < masked.Length; i++)
        {
            depth += Depth(masked[i]);
            if (depth == 0 && IsWordAt(masked, i, word))
            {
                if (start >= 0)
                    yield return text[start..i].Trim();
                start = i + word.Length;
            }
        }
        if (start >= 0)
            yield return text[start..].Trim();
    }

    private static bool IsWordAt(string text, int i, string word) =>
        string.CompareOrdinal(text, i, word, 0, word.Length) == 0
        && (i == 0 || !IsWordChar(text[i - 1]))
        && (i + word.Length == text.Length || !IsWordChar(text[i + word.Length]));

    private static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c == '_';

    private static string Join(params string[] parts) =>
        string.Join(' ', parts.Where(p => p.Length > 0));

    /// <summary>A declaration head with comments gone, attributes and <c>global::</c> removed and whitespace collapsed.</summary>
    private static string Clean(string head)
    {
        var text = Attribute.Replace(head, " ");
        text = text.Replace("global::", "", StringComparison.Ordinal);
        text = Whitespace.Replace(text, " ").Trim().TrimEnd(';').Trim();
        return text;
    }

    /// <summary>
    /// The logical statements of the code: lines joined while a bracket is open, or while the
    /// next line continues the declaration (a <c>where</c> clause, a base list, an expression
    /// body), with comments removed. Each comes with its first line's number.
    /// </summary>
    private static IEnumerable<(int Line, string Statement)> Statements(string code)
    {
        var lines = code.Replace("\r\n", "\n", StringComparison.Ordinal)
            .Split('\n')
            .Select(StripComment)
            .ToList();
        var buffer = new StringBuilder();
        var start = 0;
        var depth = 0;

        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i].Trim();
            if (buffer.Length == 0)
            {
                if (line.Length == 0)
                    continue;
                start = i + 1;
            }

            buffer.Append(' ').Append(line);
            depth += Mask(line)
                .Sum(c =>
                    c is '(' or '[' ? 1
                    : c is ')' or ']' ? -1
                    : 0
                );
            if (depth > 0 || Continues(line, NextLine(lines, i)))
                continue;

            yield return (start, buffer.ToString().Trim());
            buffer.Clear();
            depth = 0;
        }

        if (buffer.Length > 0)
            yield return (start, buffer.ToString().Trim());
    }

    private static string NextLine(List<string> lines, int i) =>
        lines.Skip(i + 1).Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) ?? "";

    private static bool Continues(string line, string next) =>
        line.EndsWith(':')
        || line.EndsWith("=>", StringComparison.Ordinal)
        || line.EndsWith('=')
        || next.StartsWith("where ", StringComparison.Ordinal)
        || next.StartsWith(':')
        || next.StartsWith("=>", StringComparison.Ordinal);

    private static string StripComment(string line)
    {
        var comment = Mask(line).IndexOf("//", StringComparison.Ordinal);
        return comment < 0 ? line : line[..comment];
    }

    /// <summary>The text with each string or char literal's content blanked, so brackets inside one are not counted. Same length as the input.</summary>
    private static string Mask(string text) =>
        Literal.Replace(text, m => m.Value[0] + new string('_', m.Length - 2) + m.Value[^1]);

    private static int Depth(char c) =>
        c switch
        {
            '(' or '[' or '<' or '{' => 1,
            ')' or ']' or '>' or '}' => -1,
            _ => 0,
        };

    /// <summary>The index of the first <paramref name="c"/> outside every bracket, or -1.</summary>
    private static int TopLevelIndex(string masked, char c)
    {
        var depth = 0;
        for (var i = 0; i < masked.Length; i++)
        {
            if (masked[i] == c && depth == 0)
                return i;
            if (masked[i] is '(' or '[')
                depth++;
            else if (masked[i] is ')' or ']')
                depth--;
        }
        return -1;
    }

    /// <summary>The index of a top-level <c>=&gt;</c>, or -1.</summary>
    private static int TopLevelArrow(string text)
    {
        var masked = Mask(text);
        var depth = 0;
        for (var i = 0; i < masked.Length - 1; i++)
        {
            if (masked[i] is '(' or '[')
                depth++;
            else if (masked[i] is ')' or ']')
                depth--;
            else if (depth == 0 && masked[i] == '=' && masked[i + 1] == '>')
                return i;
        }
        return -1;
    }

    /// <summary>The index of a top-level <c>=</c> that assigns (not <c>==</c>, <c>=&gt;</c>, <c>&lt;=</c>, <c>&gt;=</c> or <c>!=</c>), or -1.</summary>
    private static int TopLevelAssignment(string text)
    {
        var masked = Mask(text);
        var depth = 0;
        for (var i = 0; i < masked.Length; i++)
        {
            depth += Depth(masked[i]);
            if (depth != 0 || masked[i] != '=')
                continue;
            var before = i > 0 ? masked[i - 1] : ' ';
            var after = i + 1 < masked.Length ? masked[i + 1] : ' ';
            if (before is not ('=' or '!' or '<' or '>') && after is not ('=' or '>'))
                return i;
        }
        return -1;
    }

    /// <summary>The block that opens at <paramref name="brace"/>: its content, and whether it closes in the same statement.</summary>
    private static BraceBlock Block(string statement, string masked, int brace)
    {
        var close = Close(masked, brace, '{', '}');
        return close < 0
            ? new BraceBlock(statement[(brace + 1)..], Closed: false)
            : new BraceBlock(statement[(brace + 1)..close], Closed: true);
    }

    /// <summary>The index of the bracket closing the one at <paramref name="open"/>, or -1.</summary>
    private static int Close(string text, int open, char opening = '(', char closing = ')')
    {
        var masked = Mask(text);
        var depth = 0;
        for (var i = open; i < masked.Length; i++)
        {
            if (masked[i] == opening)
                depth++;
            else if (masked[i] == closing && --depth == 0)
                return i;
        }
        return -1;
    }

    /// <summary>The index of the bracket opening the one closing at <paramref name="close"/>, or -1.</summary>
    private static int Open(string text, int close, char opening = '(', char closing = ')')
    {
        var masked = Mask(text);
        var depth = 0;
        for (var i = close; i >= 0; i--)
        {
            if (masked[i] == closing)
                depth++;
            else if (masked[i] == opening && --depth == 0)
                return i;
        }
        return -1;
    }

    /// <summary>The text split at each top-level <paramref name="separator"/>, each part trimmed.</summary>
    private static List<string> SplitTopLevel(string text, char separator)
    {
        var masked = Mask(text);
        var parts = new List<string>();
        var depth = 0;
        var start = 0;
        for (var i = 0; i < masked.Length; i++)
        {
            depth += Depth(masked[i]);
            if (depth == 0 && masked[i] == separator)
            {
                parts.Add(text[start..i].Trim());
                start = i + 1;
            }
        }
        parts.Add(text[start..].Trim());
        return parts;
    }
}
