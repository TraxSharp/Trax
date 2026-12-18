using System.Globalization;
using Trax.Core.Extensions;

namespace Trax.StateMachine.Gherkin.Lexical;

/// <summary>
/// Reads a lexicon's lines into <see cref="LxDoc"/>. A keyword belongs under a fixed kind of block and attaches to the
/// nearest one open, closing every block opened after it; anywhere else it is a problem. Each keyword has one form,
/// and a line not in it is a problem naming the form.
/// </summary>
internal sealed class LexiconParser
{
    private readonly List<LexProblem> _problems = [];
    private readonly LxDoc _doc = new();
    private readonly List<(Block Block, object? Node)> _open = [(Block.Root, null)];
    private bool _started;

    internal static (LxDoc Doc, List<LexProblem> Problems) Parse(IReadOnlyList<LexLine> lines)
    {
        var parser = new LexiconParser();
        foreach (var line in lines)
            parser.Line(line);
        return (parser._doc, parser._problems);
    }

    private void Line(LexLine line)
    {
        var keyword = line.Keyword;
        var first = !_started;
        _started = true;

        var at = _open.FindLastIndex(o => keyword.Under.Contains(o.Block));
        if (at < 0)
        {
            var under = string.Join(
                " or ",
                keyword.Under.Select(b => $"a '{LexiconSyntax.Opener(b)}' block")
            );
            if (keyword.Under is [Block.Root])
                under = "the top level, before any block";
            _problems.Add(new LexProblem(line.Number, $"'{keyword.Text}' belongs under {under}."));
            // A block opened in the wrong place still opens, so the lines under it are not each refused again.
            if (keyword.Opens is { } lost)
                _open.Add((lost, null));
            return;
        }
        _open.RemoveRange(at + 1, _open.Count - at - 1);
        if (
            string.Equals(keyword.Text, "Version:", StringComparison.Ordinal)
            && _open[at].Block == Block.Root
            && !first
        )
        {
            _problems.Add(
                new LexProblem(line.Number, "'Version: 1' is the first line of a lexicon.")
            );
            return;
        }
        if (line.Broken)
        {
            _open.Add((keyword.Opens.NotNull().Value, null));
            return;
        }
        var parent = _open[at].Node;
        object? opened = null;
        try
        {
            NoUrl(line, _open[at].Block);
            var cursor = new Cursor(line);
            opened = Read(line, cursor, _open[at].Block, parent);
            cursor.End();
        }
        catch (FormErrorException error)
        {
            _problems.Add(new LexProblem(line.Number, error.Message));
        }
        if (keyword.Opens is { } block)
            _open.Add((block, opened));
    }

    // Reads one line into its parent, and returns the node a block-opening line opens. A parent is null when the line
    // that opened it was a problem: the line is still read, so its own mistakes are reported, and then dropped.
    private object? Read(LexLine line, Cursor c, Block under, object? parent)
    {
        var n = line.Number;
        switch (line.Keyword.Text)
        {
            case "Version:":
                return ReadVersion(c, under, parent, n);
            case "Trains in:":
                return ReadTrainsIn(c, n);
            case "Actor:":
            {
                var actor = new LxActor(c.Word("the actor's name"), c.Text("the actor's noun"), n);
                _doc.Actors.Add(actor);
                return actor;
            }
            case "Roles:":
                return ReadRoles(c, parent, n);
            case "Any signed-in":
                return ReadAnySignedIn(parent, n);
            case "Constant:":
                return ReadConstant(c, n);
            case "Type:":
            {
                var type = new LxType(c.Word("the type's name"), n);
                _doc.Types.Add(type);
                return type;
            }
            case "Values:":
                return ReadValues(c, parent, n);
            case "Has:":
                (parent as LxType)?.Has.Add(c.Field(partial: false));
                return null;
            case "Machine:":
                return OpenMachine(c, n);
            case "View:":
                return OpenView(c, n);
            case "Reads:":
                return ReadReads(c, parent, n);
            case "Field:":
                return ReadViewField(c, parent, n);
            case "Label:":
                (parent as LxViewField)?.Labels.Add(
                    new LxLabel(c.Word("a state"), c.Text("the label"), n)
                );
                return null;
            case "Decision:":
                return OpenDecision(c, n);
        }
        return parent switch
        {
            LxMachine machine => ReadMachine(line, c, machine),
            LxState state => ReadState(line, c, state),
            LxTrigger trigger => ReadTrigger(line, c, trigger),
            LxGuard guard => ReadGuard(line, c, guard),
            LxRuns runs => ReadRuns(line, c, runs),
            LxDecision decision => ReadDecision(line, c, decision),
            LxDecides decides => ReadDecides(line, c, decides),
            _ => Discard(line, c, under),
        };
    }

    private object? ReadVersion(Cursor c, Block under, object? parent, int n)
    {
        var version = c.Integer();
        if (under == Block.Root)
        {
            if (_doc.Version is not null)
                throw Again("Version:", _doc.VersionLine);
            _doc.Version = version;
            _doc.VersionLine = n;
        }
        else if (parent is LxMachine m)
        {
            if (m.Version is not null)
                throw Again("Version:", m.VersionLine);
            m.Version = version;
            m.VersionLine = n;
        }
        return null;
    }

    private object? ReadTrainsIn(Cursor c, int n)
    {
        var ns = c.Word("a namespace");
        if (_doc.TrainsIn is not null)
            throw Again("Trains in:", _doc.TrainsInLine);
        _doc.TrainsIn = ns;
        _doc.TrainsInLine = n;
        return null;
    }

    private static object? ReadRoles(Cursor c, object? parent, int n)
    {
        var roles = c.Words("a role");
        if (parent is LxActor a)
        {
            if (a.Roles is not null)
                throw Again("Roles:", a.RolesLine);
            a.Roles = roles;
            a.RolesLine = n;
        }
        return null;
    }

    private static object? ReadAnySignedIn(object? parent, int n)
    {
        if (parent is LxActor any)
        {
            if (any.AnyLine != 0)
                throw Again("Any signed-in", any.AnyLine);
            any.AnyLine = n;
        }
        return null;
    }

    private object? ReadConstant(Cursor c, int n)
    {
        var name = c.Word("the constant's name");
        c.Expect("is");
        _doc.Constants.Add(new LxConstant(name, c.Value(), n));
        return null;
    }

    private static object? ReadValues(Cursor c, object? parent, int n)
    {
        var values = TypeValues(c);
        if (parent is LxType t)
        {
            if (t.Values is not null)
                throw Again("Values:", t.ValuesLine);
            t.Values = values;
            t.ValuesLine = n;
        }
        return null;
    }

    private LxMachine OpenMachine(Cursor c, int n)
    {
        var id = c.Word("the machine's id");
        var noun = c.AtEnd ? null : c.Text("the machine's noun");
        var machine = new LxMachine(id, noun, n);
        _doc.Machines.Add(machine);
        return machine;
    }

    private LxView OpenView(Cursor c, int n)
    {
        var view = new LxView(c.Text("the view's name"), n);
        _doc.Views.Add(view);
        return view;
    }

    private static object? ReadReads(Cursor c, object? parent, int n)
    {
        var reads = c.Words("a machine");
        if (parent is LxView v)
        {
            if (v.Reads is not null)
                throw Again("Reads:", v.ReadsLine);
            v.Reads = reads;
            v.ReadsLine = n;
        }
        return null;
    }

    private static LxViewField ReadViewField(Cursor c, object? parent, int n)
    {
        var name = c.Word("the field's name");
        c.Expect("from");
        var possessive = c.Word("<machine>'s");
        if (!possessive.EndsWith("'s", StringComparison.Ordinal) || possessive.Length < 3)
            throw c.Form($"'{possessive}' is not a machine's: write '<machine>'s <field>'");
        var source = c.Word("the field or state it shows");
        var field = new LxViewField(name, possessive[..^2], source, n);
        (parent as LxView)?.Fields.Add(field);
        return field;
    }

    // The parent was a problem: read the line for its own form against a throwaway parent, then drop it.
    private static object? Discard(LexLine line, Cursor c, Block under) =>
        under switch
        {
            Block.Machine => ReadMachine(line, c, new LxMachine("x", noun: null, 0)),
            Block.State => ReadState(line, c, new LxState("X", "x", committed: false, 0)),
            Block.Trigger => ReadTrigger(line, c, new LxTrigger("X", "x", 0)),
            Block.Guard => ReadGuard(
                line,
                c,
                new LxGuard("x", new LxRule([], Connective: null, 0), 0)
            ),
            Block.Runs => ReadRuns(line, c, new LxRuns("X", "X", 0)),
            Block.Spawns => ReadRuns(line, c, new LxRuns("x", "X", 0) { Spawns = true }),
            Block.Decision => ReadDecision(
                line,
                c,
                new LxDecision("x", "x", DecisionKinds.Choice, 0)
            ),
            Block.Decides => ReadDecides(line, c, new LxDecides("x", "X", 0)),
            _ => null,
        };

    private static object? ReadMachine(LexLine line, Cursor c, LxMachine m)
    {
        var n = line.Number;
        switch (line.Keyword.Text)
        {
            case "Owned by:":
            case "Read by:":
                return ReadActors(line, c, m, n);
            case "System":
            case "System at:":
            case "System keyed by:":
                return ReadSystem(line, c, m, n);
            case "Started by:":
                if (m.Start is not null)
                    throw Again("Started by:", m.StartLine);
                m.Start = c.Text("the phrase");
                m.StartLine = n;
                return null;
            case "Begins in:":
                if (m.Initial is not null)
                    throw Again("Begins in:", m.InitialLine);
                m.Initial = c.Word("a state");
                m.InitialLine = n;
                return null;
            case "Migrates from:":
                return AddMigration(c, m, n);
            case "Differential":
                if (m.DifferentialLine != 0)
                    throw Again("Differential", m.DifferentialLine);
                m.DifferentialLine = n;
                return null;
            case "Starts with:":
                if (m.StartsWith is not null)
                    throw Again("Starts with:", m.StartsWithLine);
                m.StartsWith = c.Assignments();
                m.StartsWithLine = n;
                return null;
            case "Context:":
                m.Context.Add(c.Field(partial: true));
                return null;
            case "State:":
                return NewState(c, m, n);
            case "Trigger:":
                return NewTrigger(c, m, n);
            case "Guard:":
                return NewGuard(c, m, n);
            case "Runs:":
                return NewRuns(c, m, n);
            case "Spawns:":
                return NewSpawns(c, m, n);
            case "Decides:":
                return NewDecides(c, m, n);
            case "Link:":
                return AddLink(c, m, n);
            case "Rule:":
            case "Reduction:":
            case "Lookup:":
                return AddHandler(line, c, m, n);
        }
        throw new InvalidOperationException($"{line.Keyword.Text} has no reader under Machine:.");
    }

    private static object? ReadSystem(LexLine line, Cursor c, LxMachine m, int n)
    {
        if (m.SystemLine != 0)
            throw Again("System", m.SystemLine);
        if (string.Equals(line.Keyword.Text, "System at:", StringComparison.Ordinal))
            m.SystemAt = c.Word("the system key");
        if (string.Equals(line.Keyword.Text, "System keyed by:", StringComparison.Ordinal))
            m.KeyedBy = c.Words("a key part");
        m.SystemLine = n;
        return null;
    }

    private static object? AddMigration(Cursor c, LxMachine m, int n)
    {
        var from = c.Integer();
        c.Expect("with");
        m.Migrations.Add(new LxMigration(from, c.Word("the migration's type"), n));
        return null;
    }

    private static LxState NewState(Cursor c, LxMachine m, int n)
    {
        var name = c.Word("the state's name");
        var phrase = c.Text("the state's phrase");
        var committed = false;
        string? ends = null;
        if (c.Peek.Is("ends") || c.Peek.Is("fails"))
            ends = c.Next("'ends' or 'fails'").Is("ends") ? "done" : "failed";
        else if (!c.AtEnd)
        {
            c.Expect("committed");
            committed = true;
        }
        var state = new LxState(name, phrase, committed, n) { Ends = ends };
        m.States.Add(state);
        return state;
    }

    private static LxTrigger NewTrigger(Cursor c, LxMachine m, int n)
    {
        var trigger = new LxTrigger(
            c.Word("the trigger's name"),
            c.Text("the trigger's phrase"),
            n
        );
        m.Triggers.Add(trigger);
        return trigger;
    }

    private static LxGuard NewGuard(Cursor c, LxMachine m, int n)
    {
        var name = c.Word("the guard's name");
        c.Expect("when");
        var guard = new LxGuard(name, c.Rule(), n);
        m.Guards.Add(guard);
        return guard;
    }

    private static LxRuns NewRuns(Cursor c, LxMachine m, int n)
    {
        var train = c.Word("the train");
        c.Expect("in");
        var runs = new LxRuns(train, c.Word("the state it runs in"), n);
        m.Runs.Add(runs);
        return runs;
    }

    // A Spawns: block reads as a Runs: block whose train is the machine it starts.
    private static LxRuns NewSpawns(Cursor c, LxMachine m, int n)
    {
        var child = c.Word("the machine it spawns");
        c.Expect("in");
        var spawns = new LxRuns(child, c.Word("the state it spawns in"), n) { Spawns = true };
        m.Spawns.Add(spawns);
        return spawns;
    }

    private static LxDecides NewDecides(Cursor c, LxMachine m, int n)
    {
        var decision = c.Word("the decision");
        c.Expect("in");
        var decides = new LxDecides(decision, c.Word("the state that decides"), n);
        m.Decides.Add(decides);
        return decides;
    }

    private static object? AddLink(Cursor c, LxMachine m, int n)
    {
        var phrase = c.Text("the link's phrase");
        c.Expect("to");
        var machine = c.Word("a machine");
        c.Expect("by");
        m.Links.Add(new LxLink(phrase, machine, c.Word("a context field"), n));
        return null;
    }

    private static object? AddRule(Cursor c, LxMachine m, int n)
    {
        var name = c.Word("the rule's name");
        c.Expect("with");
        var type = c.Word("the rule's type");
        c.Comma();
        c.Expect("example");
        var example = c.Next("true or false");
        if (!example.Is("true") && !example.Is("false"))
            throw c.Form("a rule's example is true or false");
        m.Rules.Add(new LxHandler(name, type, example.Is("true"), ReductionExample: null, n));
        return null;
    }

    private static object? AddReduction(Cursor c, LxMachine m, int n)
    {
        var name = c.Word("the reduction's name");
        c.Expect("with");
        var type = c.Word("the reduction's type");
        c.Comma();
        c.Expect("example");
        m.Reductions.Add(new LxHandler(name, type, RuleExample: null, c.Assignments(), n));
        return null;
    }

    // Who owns the machine's instances, or who reads every owner's: a list of actors, said once.
    private static object? ReadActors(LexLine line, Cursor c, LxMachine m, int n)
    {
        if (string.Equals(line.Keyword.Text, "Owned by:", StringComparison.Ordinal))
        {
            if (m.OwnedBy is not null)
                throw Again("Owned by:", m.OwnedLine);
            m.OwnedBy = c.Words("an actor");
            m.OwnedLine = n;
            return null;
        }
        if (m.ReadBy is not null)
            throw Again("Read by:", m.ReadByLine);
        m.ReadBy = c.Words("an actor");
        m.ReadByLine = n;
        return null;
    }

    // A line that binds a name the machine uses to a C# class: a custom rule, a custom reduction or a lookup.
    private static object? AddHandler(LexLine line, Cursor c, LxMachine m, int n) =>
        line.Keyword.Text switch
        {
            "Rule:" => AddRule(c, m, n),
            "Reduction:" => AddReduction(c, m, n),
            _ => AddLookup(c, m, n),
        };

    private static object? AddLookup(Cursor c, LxMachine m, int n)
    {
        var name = c.Word("the lookup's name");
        if (c.Peek.Is("from"))
        {
            // The context fields the host's delegate is given, up to the example.
            c.Expect("from");
            var from = new List<string> { c.Word("a context field") };
            while (c.TryComma() && !c.Peek.Is("example"))
                from.Add(c.Word("a context field"));
            c.Expect("example");
            m.Lookups.Add(new LxLookup(name, Type: null, c.Value(), n) { From = from });
            return null;
        }
        c.Expect("with");
        var type = c.Word("the lookup's type");
        c.Comma();
        c.Expect("example");
        m.Lookups.Add(new LxLookup(name, type, c.Value(), n));
        return null;
    }

    private static object? ReadState(LexLine line, Cursor c, LxState state)
    {
        switch (line.Keyword.Text)
        {
            case "Requires:":
                if (state.Requires is not null)
                    throw Again("Requires:", state.Requires.Line);
                state.Requires = c.Rule();
                return null;
            case "Context:":
                (state.Context ??= []).Add(c.Field(partial: false));
                return null;
        }
        throw new InvalidOperationException($"{line.Keyword.Text} has no reader under State:.");
    }

    // The first guard a line names is the trigger's guard; any after it are checks, in order and before those of any
    // Also guarded by: line, so the order written is the order they are tried in.
    private static void GuardedBy(LxTrigger trigger, List<string> guards, int line)
    {
        if (trigger.Guard is not null)
            throw Again("Guarded by:", trigger.GuardLine);
        trigger.Guard = guards[0];
        trigger.GuardLine = line;
        trigger.Checks.InsertRange(0, guards.Skip(1).Select(g => (g, line)));
    }

    // What a trigger needs to move and who fires it: its guard, the guards it also needs, the actors who move another
    // owner's instance with it.
    private static object? Who(LexLine line, Cursor c, LxTrigger trigger, int n)
    {
        switch (line.Keyword.Text)
        {
            case "Guarded by:":
                GuardedBy(trigger, c.Words("a guard"), n);
                return null;
            case "Also guarded by:":
                trigger.Checks.Add((c.Word("a guard"), n));
                return null;
        }
        if (trigger.MovedBy is not null)
            throw Again("Moved by:", trigger.MovedByLine);
        trigger.MovedBy = c.Words("an actor");
        trigger.MovedByLine = n;
        return null;
    }

    private static object? ReadTrigger(LexLine line, Cursor c, LxTrigger trigger)
    {
        var n = line.Number;
        void Reduce(LxReduce reduce)
        {
            if (trigger.Reduce is { } earlier)
                throw new FormErrorException(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"a trigger reduces once, and line {earlier.Line} already does: one of Sets:, Keeps, Clears, "
                    ) + "Resets or Reduces with:."
                );
            trigger.Reduce = reduce;
        }
        switch (line.Keyword.Text)
        {
            case "Input:":
                trigger.Input.Add(c.Field(partial: false));
                return null;
            case "Sets:":
                Reduce(new LxReduce("set", c.Sets(), Name: null, n));
                return null;
            case "Keeps":
                Reduce(new LxReduce("keep", Steps: null, Name: null, n));
                return null;
            case "Clears":
                Reduce(new LxReduce("clear", Steps: null, Name: null, n));
                return null;
            case "Resets":
                Reduce(new LxReduce("reset", Steps: null, Name: null, n));
                return null;
            case "Reduces with:":
                Reduce(new LxReduce("custom", Steps: null, c.Word("a reduction"), n));
                return null;
            case "Guarded by:":
            case "Also guarded by:":
            case "Moved by:":
                return Who(line, c, trigger, n);
            case "Effect:":
            {
                if (trigger.Effect is { } earlier)
                    throw Again("Effect:", earlier.Line);
                var type = c.Word("the effect's type");
                string? prefix = null;
                c.Comma();
                if (c.Peek.Is("key"))
                {
                    c.Expect("key");
                    c.Expect("prefix");
                    prefix = c.Text("the key prefix");
                    c.Comma();
                }
                c.Expect("example");
                trigger.Effect = new LxEffect(type, prefix, c.Text("the example receipt"), n);
                return null;
            }
        }
        throw new InvalidOperationException($"{line.Keyword.Text} has no reader under Trigger:.");
    }

    private static object? ReadGuard(LexLine line, Cursor c, LxGuard guard)
    {
        var n = line.Number;
        switch (line.Keyword.Text)
        {
            case "Holds:":
                if (guard.Holds is not null)
                    throw Again("Holds:", guard.HoldsLine);
                guard.Holds = c.Text("the phrase");
                guard.HoldsLine = n;
                return null;
            case "Fails:":
                if (guard.Fails is not null)
                    throw Again("Fails:", guard.FailsLine);
                guard.Fails = c.Text("the phrase");
                guard.FailsLine = n;
                return null;
        }
        throw new InvalidOperationException($"{line.Keyword.Text} has no reader under Guard:.");
    }

    private static object? ReadRuns(LexLine line, Cursor c, LxRuns runs)
    {
        var n = line.Number;
        switch (line.Keyword.Text)
        {
            case "Input:":
            {
                var field = c.Word("the train's input field");
                c.Expect("from");
                var from = c.Peek.Is("the") ? Owner(c) : c.Word("a context field, or 'the owner'");
                runs.Inputs.Add(new LxInput(field, from, n));
                return null;
            }
            case "Takes:":
                if (runs.Takes)
                    throw new FormErrorException(
                        "the train's inputs are already listed on an earlier 'Takes:' line."
                    );
                runs.Takes = true;
                foreach (var field in c.Words("an input field"))
                    runs.Inputs.Add(new LxInput(field, field, n));
                return null;
            case "Returns:":
                if (runs.Returns is not null)
                    throw Again("Returns:", runs.ReturnsLine);
                runs.Returns = c.Fields();
                runs.ReturnsLine = n;
                return null;
            case "Stores:":
                do
                {
                    var output = c.Word("an output field");
                    var into = output;
                    if (c.Peek.Is("as"))
                    {
                        c.Expect("as");
                        into = c.Word("a context field");
                    }
                    runs.Stores.Add(new LxStore(output, into, n));
                } while (c.TryComma());
                return null;
            case "Sets:":
                runs.Sets.AddRange(c.Sets());
                return null;
            case "Example:":
                runs.Example.AddRange(c.Assignments());
                return null;
            case "Outcome:":
                return AddOutcome(c, runs, n);
        }
        throw new InvalidOperationException($"{line.Keyword.Text} has no reader under Runs:.");
    }

    private static object? AddOutcome(Cursor c, LxRuns runs, int n)
    {
        var phrase = c.Text("the outcome's phrase");
        c.Expect("when");
        if (c.Peek.Is("it"))
        {
            c.Expect("it");
            string kind;
            if (c.Peek.Is("fails"))
            {
                c.Expect("fails");
                kind = "failed";
            }
            else
            {
                c.Expect("is");
                if (c.Peek.Is("done"))
                {
                    c.Expect("done");
                    kind = "done";
                }
                else
                {
                    c.Expect("called");
                    c.Expect("off");
                    kind = "cancelled";
                }
            }
            runs.Outcomes.Add(new LxOutcome(phrase, kind, When: null, n));
        }
        else
            runs.Outcomes.Add(new LxOutcome(phrase, "done", c.Rule(), n));
        return null;
    }

    // A decision's words reach the decider, and where it sends them is never the lexicon's to say: no line of a decision,
    // or of a state's Decides: block, holds a URL.
    private static void NoUrl(LexLine line, Block under)
    {
        if (
            !string.Equals(line.Keyword.Text, "Decision:", StringComparison.Ordinal)
            && !string.Equals(line.Keyword.Text, "Decides:", StringComparison.Ordinal)
            && under is not (Block.Decision or Block.Decides)
        )
            return;
        if (line.Tokens.Any(t => Trax.StateMachine.Features.DeclaredDecision.HasUrl(t.Value)))
            throw new FormErrorException(
                "a decision holds no URL. Its words reach the decider, and where the decider sends them is set "
                    + "where it is run, never in the lexicon."
            );
    }

    private LxDecision OpenDecision(Cursor c, int n)
    {
        var id = c.Word("the decision's id");
        var question = c.Text("the question");
        var kind = DecisionKinds.Choice;
        if (c.Peek.Is("yes"))
        {
            c.Expect("yes");
            c.Expect("or");
            c.Expect("no");
            kind = DecisionKinds.YesNo;
        }
        else if (!c.AtEnd)
        {
            c.Expect("on");
            c.Expect("a");
            c.Expect("scale");
            kind = DecisionKinds.Score;
        }
        var decision = new LxDecision(id, question, kind, n);
        _doc.Decisions.Add(decision);
        return decision;
    }

    private static object? ReadDecision(LexLine line, Cursor c, LxDecision d)
    {
        var n = line.Number;
        switch (line.Keyword.Text)
        {
            case "About:":
                if (d.About is not null)
                    throw Again("About:", d.AboutLine);
                d.About = c.Word("the context field it judges");
                d.AboutLine = n;
                return null;
            case "Option:":
            case "Level:":
                d.Options.Add(
                    ReadOption(
                        c,
                        string.Equals(line.Keyword.Text, "Level:", StringComparison.Ordinal),
                        n
                    )
                );
                return null;
            case "At least:":
                if (d.AtLeast is not null)
                    throw Again("At least:", d.AtLeastLine);
                d.AtLeast = Bar(c);
                d.AtLeastLine = n;
                return null;
            case "Refuses to guess":
                if (d.RefusesLine != 0)
                    throw Again("Refuses to guess", d.RefusesLine);
                d.RefusesLine = n;
                return null;
            case "Eval:":
                if (d.Eval is not null)
                    throw Again("Eval:", d.EvalLine);
                c.Expect("at");
                c.Expect("least");
                d.Eval = Bar(c);
                d.EvalLine = n;
                return null;
            case "Decided by:":
                if (d.Decider is not null)
                    throw Again("Decided by:", d.DeciderLine);
                d.Decider = c.Word("the decider's key");
                d.DeciderLine = n;
                return null;
        }
        throw new InvalidOperationException($"{line.Keyword.Text} has no reader under Decision:.");
    }

    // Option: <Name> "<description>" at <bar> costly, the last three each optional.
    private static LxOption ReadOption(Cursor c, bool level, int n)
    {
        var name = c.Word("the answer's name");
        var description = c.Peek.Kind == TokenKind.Text ? c.Text("what it means") : null;
        double? bar = null;
        if (c.Peek.Is("at"))
        {
            c.Expect("at");
            bar = Bar(c);
        }
        var costly = false;
        if (!c.AtEnd)
        {
            c.Expect("costly");
            costly = true;
        }
        return new LxOption(name, description, bar, costly, level, n);
    }

    // A bar: a confidence from 0 to 1.
    private static double Bar(Cursor c)
    {
        var token = c.Next("a number from 0 to 1");
        if (!LexiconSyntax.Number(token, out var bar) || bar < 0 || bar > 1)
            throw c.Form($"'{token}' is where a number from 0 to 1 goes");
        return bar;
    }

    private static object? ReadDecides(LexLine line, Cursor c, LxDecides decides)
    {
        if (!string.Equals(line.Keyword.Text, "Outcome:", StringComparison.Ordinal))
            throw new InvalidOperationException(
                $"{line.Keyword.Text} has no reader under Decides:."
            );
        var n = line.Number;
        var phrase = c.Text("the outcome's phrase");
        c.Expect("when");
        if (c.Peek.Is("it"))
        {
            decides.Outcomes.Add(new LxDecisionOutcome(phrase, ItFails(c), [], When: null, n));
            return null;
        }
        if (c.Peek.Is("unsure") && c.PeekAt(1).Value.Length == 0)
        {
            c.Expect("unsure");
            decides.Outcomes.Add(new LxDecisionOutcome(phrase, "unsure", [], When: null, n));
            return null;
        }
        if (c.PeekAt(1).Value.Length != 0 && !c.PeekAt(1).Is("and") && !c.PeekAt(1).Is("or"))
            throw c.Form(
                "a decision's outcome starts with the answer it takes: 'when <Option>', or 'when <Option> and <rule>'"
            );
        var answers = new List<string> { c.Word("the answer it takes") };
        LxRule? when = null;
        if (c.Peek.Is("or"))
        {
            while (c.Peek.Is("or"))
            {
                c.Expect("or");
                answers.Add(c.Word("the answer it takes"));
            }
            if (c.Peek.Is("and"))
                throw new FormErrorException(
                    "an outcome that takes several answers has no rule of its own: give each answer its own outcome."
                );
        }
        else if (c.Peek.Is("and"))
        {
            c.Expect("and");
            when = c.Rule();
            if (string.Equals(when.Connective, "or", StringComparison.Ordinal))
                throw new FormErrorException(
                    "a rule joins its parts with 'and' or with 'or', never both on one line, and an answer is "
                        + "joined to its rule with 'and'. A rule that needs both is a custom rule, written in C# "
                        + "and named here."
                );
        }
        decides.Outcomes.Add(new LxDecisionOutcome(phrase, "done", answers, when, n));
        return null;
    }

    // "it fails" or "it is called off": a decision is never just done, it is done with an answer.
    private static string ItFails(Cursor c)
    {
        c.Expect("it");
        if (c.Peek.Is("fails"))
        {
            c.Expect("fails");
            return "failed";
        }
        c.Expect("is");
        if (c.Peek.Is("done"))
            throw c.Form(
                "a decision is done with an answer, so its outcome says which: 'when <Option>'"
            );
        c.Expect("called");
        c.Expect("off");
        return "cancelled";
    }

    private static string Owner(Cursor c)
    {
        c.Expect("the");
        c.Expect("owner");
        return "$owner";
    }

    // Values: "S", "M", "L"   or   Values: A to J, each followed by 1 to 10
    private static List<string> TypeValues(Cursor c)
    {
        if (c.Peek.Kind == TokenKind.Text)
        {
            var listed = new List<string> { c.Text("a value") };
            while (c.TryComma())
                listed.Add(c.Text("a value"));
            return listed;
        }
        var values = Range(c);
        if (c.TryComma())
        {
            c.Expect("each");
            c.Expect("followed");
            c.Expect("by");
            var tails = Range(c);
            if ((long)values.Count * tails.Count > MaxValues)
                throw c.Form($"the two ranges make more than {MaxValues} values");
            values = values.SelectMany(v => tails.Select(t => v + t)).ToList();
        }
        return values;
    }

    /// <summary>The most values a <c>Values:</c> line gives, ranges multiplied.</summary>
    internal const int MaxValues = 1000;

    private static List<string> Range(Cursor c)
    {
        var from = c.Word("the first of a range");
        c.Expect("to");
        var to = c.Word("the last of a range");
        if (
            long.TryParse(from, System.Globalization.CultureInfo.InvariantCulture, out var a)
            && long.TryParse(to, System.Globalization.CultureInfo.InvariantCulture, out var b)
            && a <= b
        )
        {
            if (b - a >= MaxValues)
                throw c.Form($"'{from} to {to}' is more than {MaxValues} values");
            var numbers = new List<string>();
            for (var i = a; i <= b; i++)
                numbers.Add(i.ToString(System.Globalization.CultureInfo.InvariantCulture));
            return numbers;
        }
        if (
            from.Length == 1
            && to.Length == 1
            && Letter(from[0])
            && Letter(to[0])
            && from[0] <= to[0]
            && char.IsUpper(from[0]) == char.IsUpper(to[0])
        )
            return Enumerable
                .Range(from[0], to[0] - from[0] + 1)
                .Select(i => ((char)i).ToString())
                .ToList();
        throw c.Form(
            $"'{from} to {to}' is not a range: two letters from A to Z (or a to z), or two whole numbers, the first "
                + "not after the last"
        );
    }

    private static bool Letter(char c) => c is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z');

    private static FormErrorException Again(string keyword, int line) =>
        new(
            string.Create(
                CultureInfo.InvariantCulture,
                $"'{keyword}' is already given at line {line}, and is given once."
            )
        );
}
