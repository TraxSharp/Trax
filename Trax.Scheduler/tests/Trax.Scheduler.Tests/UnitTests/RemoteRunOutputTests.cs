using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using System.Text.Json.Serialization;
using AwesomeAssertions;
using Trax.Core.Exceptions;
using Trax.Core.Extensions;
using Trax.Scheduler.Services.RunExecutor;

namespace Trax.Scheduler.Tests.UnitTests;

/// <summary>
/// Which type a remote run's output is read into on the calling side: the expected type when it
/// is concrete, whatever the response names, and otherwise only an already-loaded implementation
/// of it that the response names. Enforces
/// <c>docs/adr/0006-a-runner-requires-an-authorization-posture.md</c>.
/// </summary>
[Property("adr", "docs/adr/0006-a-runner-requires-an-authorization-posture.md")]
[TestFixture]
public class RemoteRunOutputTests
{
    private const string Adr = "docs/adr/0006-a-runner-requires-an-authorization-posture.md";

    public interface IShape
    {
        string Name { get; }
    }

    public abstract record ShapeBase : IShape
    {
        public string Name { get; init; } = "";
    }

    public record Circle : ShapeBase
    {
        public double Radius { get; init; }
    }

    public record Unrelated
    {
        public string Name { get; init; } = "";
    }

    [Test]
    public void AnImplementationFromAnUnrelatedAssembly_IsRefused_EvenThoughItIsLoaded()
    {
        // Stream is declared in CoreLib; GZipStream, loaded here, is in System.IO.Compression,
        // which is neither the declared type's assembly nor the train's.
        var named = typeof(System.IO.Compression.GZipStream).FullName;

        FluentActions
            .Invoking(() => RemoteRunOutput.ReadAs(typeof(Stream), named))
            .Should()
            .Throw<TrainException>(Adr)
            .WithMessage("*the train's assembly*");
    }

    [Test]
    public void AnImplementationFromTheTrainsAssembly_IsRead()
    {
        var gzip = typeof(System.IO.Compression.GZipStream);

        RemoteRunOutput
            .ReadAs(typeof(Stream), gzip.FullName, [gzip.Assembly])
            .Should()
            .Be(gzip, "the train's own assembly is in reach");
    }

    [Test]
    public void AnImplementationFromTheDeclaredTypesAssembly_IsRead() =>
        RemoteRunOutput
            .ReadAs(typeof(Stream), typeof(MemoryStream).FullName)
            .Should()
            .Be(typeof(MemoryStream));

    [Test]
    public void ConcreteExpectedType_IsReadIntoItself_WhateverTheResponseNames() =>
        RemoteRunOutput
            .ReadAs(typeof(Unrelated), typeof(Circle).FullName)
            .Should()
            .Be(typeof(Unrelated), $"a concrete expected type is never swapped (see {Adr})");

    [TestCase(typeof(IShape))]
    [TestCase(typeof(ShapeBase))]
    public void InterfaceOrAbstract_ReadsTheLoadedImplementationTheResponseNames(Type expected)
    {
        RemoteRunOutput.ReadAs(expected, typeof(Circle).FullName).Should().Be(typeof(Circle));
        RemoteRunOutput
            .ReadAs(expected, typeof(Circle).AssemblyQualifiedName)
            .Should()
            .Be(typeof(Circle));

        var output = RemoteRunOutput.Read(
            """{"name":"c","radius":2}""",
            expected,
            typeof(Circle).FullName
        );
        output.Should().BeOfType<Circle>().Which.Radius.Should().Be(2);
    }

    [TestCase(typeof(IShape))]
    [TestCase(typeof(ShapeBase))]
    public void ALoadedTypeThatDoesNotImplementTheExpectedType_IsRefused(Type expected) =>
        FluentActions
            .Invoking(() => RemoteRunOutput.ReadAs(expected, typeof(Unrelated).FullName))
            .Should()
            .Throw<TrainException>(
                $"only an implementation of the expected type is read (see {Adr})"
            );

    [Test]
    public void TheExpectedTypeItself_IsRefused() =>
        FluentActions
            .Invoking(() => RemoteRunOutput.ReadAs(typeof(ShapeBase), typeof(ShapeBase).FullName))
            .Should()
            .Throw<TrainException>($"an abstract type cannot be read into (see {Adr})");

    [TestCase("Some.Assembly.That.Is.Not.Loaded.Output")]
    [TestCase("Some.Assembly.That.Is.Not.Loaded.Output, Some.Assembly")]
    [TestCase("")]
    [TestCase(null)]
    public void ANameMatchingNoLoadedImplementation_IsRefused(string? named) =>
        FluentActions
            .Invoking(() => RemoteRunOutput.ReadAs(typeof(IShape), named))
            .Should()
            .Throw<TrainException>(
                $"a type is never loaded by the name a response gives (see {Adr})"
            );

    [Test]
    public void NoOutput_ReadsAsNull() =>
        RemoteRunOutput.Read(outputJson: null, typeof(IShape), namedType: null).Should().BeNull();

    [Test]
    public void AnImplementationFromAnotherAssembly_ListedByJsonDerivedType_IsRead()
    {
        var (declared, implementation) = EmitPair(listed: true);

        RemoteRunOutput
            .ReadAs(declared, implementation.FullName)
            .Should()
            .Be(
                implementation,
                $"a [JsonDerivedType] on the declared type puts it in reach (see {Adr})"
            );
    }

    [Test]
    public void TheSameImplementation_NotListedByJsonDerivedType_IsRefused()
    {
        var (declared, implementation) = EmitPair(listed: false);

        FluentActions
            .Invoking(() => RemoteRunOutput.ReadAs(declared, implementation.FullName))
            .Should()
            .Throw<TrainException>(Adr)
            .WithMessage("*[JsonDerivedType]*");
    }

    /// <summary>
    /// An interface in one assembly and its implementation in a second, neither of them this test's or a
    /// train's. With <paramref name="listed"/> the interface carries <c>[JsonDerivedType]</c> naming the
    /// implementation, which makes the two assemblies refer to each other, so both are emitted here and the
    /// attribute names the implementation by its assembly-qualified name.
    /// </summary>
    private static (Type Declared, Type Implementation) EmitPair(bool listed)
    {
        var id = Guid.NewGuid().ToString("N");
        var declaredAssembly = $"Reach.Declared.{id}";
        var implementationAssembly = $"Reach.Listed.{id}";
        var implementationName = $"Reach.Listed{id}.Output";
        var loaded = Emitted;
        var declaredBuilder = new PersistedAssemblyBuilder(
            new AssemblyName(declaredAssembly),
            typeof(object).Assembly
        );
        var output = declaredBuilder
            .DefineDynamicModule(declaredAssembly)
            .DefineType(
                $"Reach.Declared{id}.IOutput",
                TypeAttributes.Public | TypeAttributes.Interface | TypeAttributes.Abstract
            );
        if (listed)
            output.SetCustomAttribute(
                typeof(JsonDerivedTypeAttribute).GetConstructor([typeof(Type)]).NotNull(),
                TypeArgumentBlob($"{implementationName}, {implementationAssembly}")
            );
        output.CreateType();
        loaded[declaredAssembly] = Save(declaredBuilder);
        var declared = loaded[declaredAssembly]
            .GetType($"Reach.Declared{id}.IOutput", throwOnError: true)
            .NotNull();

        var implementationBuilder = new PersistedAssemblyBuilder(
            new AssemblyName(implementationAssembly),
            typeof(object).Assembly
        );
        var implementation = implementationBuilder
            .DefineDynamicModule(implementationAssembly)
            .DefineType(
                implementationName,
                TypeAttributes.Public | TypeAttributes.Class | TypeAttributes.Sealed,
                typeof(object),
                [declared]
            );
        implementation.DefineDefaultConstructor(MethodAttributes.Public);
        implementation.CreateType();
        loaded[implementationAssembly] = Save(implementationBuilder);
        var implemented = loaded[implementationAssembly]
            .GetType(implementationName, throwOnError: true)
            .NotNull();

        return (declared, implemented);
    }

    // The emitted assemblies refer to each other by name; they are loaded from bytes, so the runtime finds them
    // only through this handler, kept for the fixture since the attribute is read again on each ReadAs.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<
        string,
        Assembly
    > Emitted = new(StringComparer.Ordinal);

    private static Assembly? ResolveEmitted(object? sender, ResolveEventArgs args) =>
        Emitted.GetValueOrDefault(new AssemblyName(args.Name).Name ?? "");

    [OneTimeSetUp]
    public void HookEmittedAssemblies() =>
        AppDomain.CurrentDomain.AssemblyResolve += ResolveEmitted;

    [OneTimeTearDown]
    public void UnhookEmittedAssemblies() =>
        AppDomain.CurrentDomain.AssemblyResolve -= ResolveEmitted;

    private static Assembly Save(PersistedAssemblyBuilder builder)
    {
        using var stream = new MemoryStream();
        builder.Save(stream);
        return Assembly.Load(stream.ToArray());
    }

    // A custom attribute blob holding one System.Type argument: the prolog, the type's name as a SerString,
    // and no named arguments (ECMA-335 II.23.3).
    private static byte[] TypeArgumentBlob(string assemblyQualifiedName)
    {
        var name = Encoding.UTF8.GetBytes(assemblyQualifiedName);
        if (name.Length > 0x7F)
            throw new ArgumentException(
                "The name is too long for a one-byte length.",
                nameof(assemblyQualifiedName)
            );
        return [0x01, 0x00, (byte)name.Length, .. name, 0x00, 0x00];
    }
}
