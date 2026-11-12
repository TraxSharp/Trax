using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Trax.Cli.Clients;

/// <summary>
/// How the client generator writes names, strings and comments into TypeScript. Everything that comes from the
/// manifest is data: a name is checked to be an identifier before it is written as one, a string is written as a JSON
/// literal, and a comment cannot close itself.
/// </summary>
internal static partial class TypeScript
{
    private static readonly HashSet<string> Reserved = new(StringComparer.Ordinal)
    {
        "break",
        "case",
        "catch",
        "class",
        "const",
        "continue",
        "debugger",
        "default",
        "delete",
        "do",
        "else",
        "enum",
        "export",
        "extends",
        "false",
        "finally",
        "for",
        "function",
        "if",
        "import",
        "in",
        "instanceof",
        "new",
        "null",
        "return",
        "super",
        "switch",
        "this",
        "throw",
        "true",
        "try",
        "typeof",
        "var",
        "void",
        "while",
        "with",
        "as",
        "implements",
        "interface",
        "let",
        "package",
        "private",
        "protected",
        "public",
        "static",
        "yield",
        "any",
        "bigint",
        "boolean",
        "number",
        "string",
        "symbol",
        "unknown",
        "never",
        "object",
        "undefined",
        "await",
        "async",
        "type",
        "of",
        "eval",
        "arguments",
        // The lib's global generic types. A generated module writes some of them (Array, Promise, Record) beside the
        // types it imports, where a type of the same name would hide the global one.
        "Array",
        "ArrayLike",
        "AsyncIterable",
        "Awaited",
        "Capitalize",
        "ConstructorParameters",
        "Exclude",
        "Extract",
        "InstanceType",
        "Iterable",
        "Iterator",
        "Lowercase",
        "Map",
        "NoInfer",
        "NonNullable",
        "Omit",
        "OmitThisParameter",
        "Parameters",
        "Partial",
        "Pick",
        "Promise",
        "PromiseLike",
        "Readonly",
        "ReadonlyArray",
        "ReadonlyMap",
        "ReadonlySet",
        "Record",
        "Required",
        "ReturnType",
        "Set",
        "ThisParameterType",
        "ThisType",
        "Uncapitalize",
        "Uppercase",
        "WeakMap",
        "WeakSet",
    };

    // The type operators. A type may be declared under one of these names, but where a type is read, `x: keyof` is
    // the start of another type, so nothing could refer to it.
    private static readonly HashSet<string> TypeOperators = new(StringComparer.Ordinal)
    {
        "keyof",
        "readonly",
        "unique",
        "infer",
    };

    private static readonly JsonSerializerOptions Json = new()
    {
        Encoder = JavaScriptEncoder.Default,
        RespectNullableAnnotations = false,
        RespectRequiredConstructorParameters = false,
    };

    /// <summary>
    /// <paramref name="name"/> as a property of a value the client sends (a variable, or an input type's field),
    /// refused when it is <c>constructor</c>. Every object has one from <c>Object.prototype</c>, so TypeScript accepts
    /// no object literal for a type that declares it optional, <c>{}</c> included, quoted or not.
    /// </summary>
    /// <param name="name">The property's name.</param>
    /// <param name="holder">What holds it, as the start of a sentence: "The input type Filter has the field".</param>
    /// <param name="fix">What to rename, as a sentence.</param>
    public static string SentProperty(string name, string holder, string fix) =>
        string.Equals(name, "constructor", StringComparison.Ordinal)
            ? throw new InvalidOperationException(
                $"{holder} 'constructor', which generated TypeScript cannot send: every JavaScript object has a "
                    + $"constructor, so TypeScript would accept no object for a type with that property. {fix}"
            )
            : name;

    /// <summary>
    /// <paramref name="name"/>, refused unless it is an identifier TypeScript accepts where a declaration names one:
    /// ASCII letters, digits, <c>_</c> and <c>$</c>, not starting with a digit, and no reserved word.
    /// </summary>
    public static string Identifier(string name, string what)
    {
        if (!IsIdentifier(name) || Reserved.Contains(name))
            throw new InvalidOperationException(
                $"The {what} '{name}' cannot name generated TypeScript: it is not an identifier, or it is a word "
                    + "TypeScript reserves. Rename it on the host."
            );
        return name;
    }

    /// <summary>
    /// <paramref name="name"/> as a type's name: <see cref="Identifier"/>, and refused when it is a type operator
    /// (<c>keyof</c>, <c>readonly</c>, <c>unique</c>, <c>infer</c>), which no type annotation can name.
    /// </summary>
    public static string TypeName(string name, string what) =>
        TypeOperators.Contains(name)
            ? throw new InvalidOperationException(
                $"The {what} '{name}' cannot name generated TypeScript: it is a word TypeScript reserves for a "
                    + "type operator. Rename it on the host."
            )
            : Identifier(name, what);

    /// <summary>
    /// Whether <paramref name="name"/> is ASCII letters, digits, <c>_</c> and <c>$</c>, not starting with a digit, and
    /// nothing after it: a trailing newline is not part of an identifier.
    /// </summary>
    public static bool IsIdentifier(string name) => IdentifierPattern.IsMatch(name);

    /// <summary>
    /// Whether <paramref name="name"/> is a member of <c>Object.prototype</c>. A state or trigger named so is found on
    /// every object a lookup reads it from, and a <c>__proto__</c> key in an object literal sets its prototype.
    /// </summary>
    public static bool IsPrototypeMember(string name) => PrototypeMembers.Contains(name);

    private static readonly HashSet<string> PrototypeMembers = new(StringComparer.Ordinal)
    {
        "__proto__",
        "__defineGetter__",
        "__defineSetter__",
        "__lookupGetter__",
        "__lookupSetter__",
        "constructor",
        "hasOwnProperty",
        "isPrototypeOf",
        "propertyIsEnumerable",
        "toLocaleString",
        "toString",
        "valueOf",
    };

    /// <summary>A string as a TypeScript literal: its JSON, so nothing in it can end the literal.</summary>
    public static string Literal(string value) => JsonSerializer.Serialize(value, Json);

    /// <summary>
    /// A doc comment holding <paramref name="text"/>, or nothing when it is empty. A <c>*/</c> in the text is broken,
    /// so the text cannot end the comment and become code. Each line terminator (CR, LF, U+0085, U+2028, U+2029)
    /// ends a line, and every other control or format character, the bidirectional controls among them, is a space,
    /// so the comment cannot make the code around it display in another order than the compiler reads it.
    /// </summary>
    public static string Doc(string? text, string indent = "")
    {
        if (string.IsNullOrWhiteSpace(text))
            return "";
        var lines = Unprintable
            .Replace(LineTerminators.Replace(text, "\n"), " ")
            .Replace("*/", "*\\/", StringComparison.Ordinal)
            .Trim()
            .Split('\n');
        if (lines.All(string.IsNullOrWhiteSpace))
            return "";
        if (lines.Length == 1)
            return $"{indent}/** {lines[0].Trim()} */\n";
        var sb = new StringBuilder().Append(indent).Append("/**\n");
        foreach (var line in lines)
            sb.Append(indent).Append(" * ").Append(line.TrimEnd()).Append('\n');
        return sb.Append(indent).Append(" */\n").ToString();
    }

    /// <summary>
    /// <paramref name="text"/> for the inside of a one-line comment: a <c>*/</c> is broken, and every run of control
    /// or format characters and line or paragraph separators is one space.
    /// </summary>
    public static string CommentText(string text) =>
        SingleLineBreaks.Replace(text, " ").Replace("*/", "*\\/", StringComparison.Ordinal);

    /// <summary>A kebab-case machine id in PascalCase: <c>topic-map</c> is <c>TopicMap</c>.</summary>
    public static string Pascal(string kebab) =>
        string.Concat(
            kebab
                .Split('-', StringSplitOptions.RemoveEmptyEntries)
                .Select(part => char.ToUpperInvariant(part[0]) + part[1..])
        );

    /// <summary>A kebab-case machine id in camelCase: <c>topic-map</c> is <c>topicMap</c>.</summary>
    public static string Camel(string kebab)
    {
        var pascal = Pascal(kebab);
        return pascal.Length == 0 ? pascal : char.ToLowerInvariant(pascal[0]) + pascal[1..];
    }

    /// <summary>The first letter of a GraphQL name in upper case: <c>startRun</c> is <c>StartRun</c>.</summary>
    public static string Upper(string name) =>
        name.Length == 0 ? name : char.ToUpperInvariant(name[0]) + name[1..];

    [GeneratedRegex(
        @"^[A-Za-z_$][A-Za-z0-9_$]*\z",
        RegexOptions.None,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex IdentifierPattern { get; }

    [GeneratedRegex(
        @"\r\n|[\r\u0085\u2028\u2029]",
        RegexOptions.None,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex LineTerminators { get; }

    [GeneratedRegex(@"[\p{Cc}\p{Cf}-[\n]]", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Unprintable { get; }

    [GeneratedRegex(
        @"[\p{Cc}\p{Cf}\p{Zl}\p{Zp}]+",
        RegexOptions.None,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex SingleLineBreaks { get; }
}
