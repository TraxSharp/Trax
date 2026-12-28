using System.CommandLine;
using System.CommandLine.Help;
using System.Reflection;
using System.Threading.Tasks;

namespace Trax.Docs.Tests.Infrastructure;

/// <summary>
/// What this checkout ships that an agent writes by name: the <c>trax</c> command tree, read from the tool's own
/// parser, and the lexicon's keywords, read from the reader's own list. Both are internal to their assemblies, so they
/// are reached by name; a rename there fails here, loudly, rather than leaving the guards checking nothing.
/// </summary>
internal static class ShippedSurface
{
    /// <summary>One <c>trax</c> command, by its path (<c>machine eval</c>), with the options it takes.</summary>
    public sealed record CliCommand(string Path, Command Command, IReadOnlyList<Option> Options);

    private static readonly Lazy<Task<RootCommand>> Root = new(LoadRootAsync);

    /// <summary>The <c>trax</c> root command, as <c>TraxCommandLine.CreateAsync</c> builds it.</summary>
    public static Task<RootCommand> CliAsync() => Root.Value;

    /// <summary>Every command under the root, depth first, hidden ones left out.</summary>
    public static async Task<IReadOnlyList<CliCommand>> CommandsAsync()
    {
        var root = await CliAsync().ConfigureAwait(false);
        var found = new List<CliCommand>();
        Walk(root, "", [], found);
        return found;
    }

    /// <summary>
    /// The options a command takes on its command line: its own and those of its parents marked recursive, the help
    /// option among them.
    /// </summary>
    public static IEnumerable<Option> OptionsOf(Command command, IEnumerable<Option> inherited) =>
        command.Options.Concat(inherited);

    /// <summary>Whether an option is one System.CommandLine adds to every tool, not one Trax wrote.</summary>
    public static bool IsBuiltIn(Option option) => option is HelpOption or VersionOption;

    /// <summary>Every name an option answers to: its name and its aliases.</summary>
    public static IEnumerable<string> NamesOf(Option option) => option.Aliases.Prepend(option.Name);

    /// <summary>Every keyword a lexicon line may start with, as the reader matches them.</summary>
    public static IReadOnlyList<string> LexiconKeywords()
    {
        var syntax =
            typeof(Trax.StateMachine.Gherkin.Lexicon).Assembly.GetType(
                "Trax.StateMachine.Gherkin.Lexical.LexiconSyntax",
                throwOnError: true
            ) ?? throw new InvalidOperationException("LexiconSyntax is gone.");
        var field =
            syntax.GetField("Keywords", BindingFlags.Static | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException(
                "LexiconSyntax.Keywords is gone; this guard reads the lexicon's keywords from it."
            );
        var keywords = (System.Collections.IEnumerable)(
            field.GetValue(null)
            ?? throw new InvalidOperationException("LexiconSyntax.Keywords is null.")
        );
        var text = new List<string>();
        foreach (var keyword in keywords)
        {
            var property =
                keyword.GetType().GetProperty("Text")
                ?? throw new InvalidOperationException("A lexicon Keyword has no Text.");
            text.Add((string)property.GetValue(keyword).NotNullOr("A lexicon keyword's Text"));
        }
        return text;
    }

    private static object NotNullOr(this object? value, string what) =>
        value ?? throw new InvalidOperationException($"{what} is null.");

    private static void Walk(
        Command command,
        string path,
        IReadOnlyList<Option> inherited,
        List<CliCommand> found
    )
    {
        var own = command.Options.Where(o => !o.Hidden).ToList();
        if (command is not RootCommand)
            found.Add(new CliCommand(path, command, own));
        var down = inherited.Concat(own.Where(o => o.Recursive)).ToList();
        foreach (var child in command.Subcommands.Where(c => !c.Hidden))
            Walk(child, path.Length == 0 ? child.Name : $"{path} {child.Name}", down, found);
    }

    private static async Task<RootCommand> LoadRootAsync()
    {
        var type =
            Assembly.Load("trax").GetType("Trax.Cli.Commands.TraxCommandLine", throwOnError: true)
            ?? throw new InvalidOperationException("TraxCommandLine is gone.");
        var create =
            type.GetMethod("CreateAsync", BindingFlags.Static | BindingFlags.Public)
            ?? throw new InvalidOperationException(
                "TraxCommandLine.CreateAsync is gone; this guard reads the command tree from it."
            );
        var task =
            (Task<RootCommand>)(
                create.Invoke(obj: null, parameters: null)
                ?? throw new InvalidOperationException("TraxCommandLine.CreateAsync returned null.")
            );
        return await task.ConfigureAwait(false);
    }
}
