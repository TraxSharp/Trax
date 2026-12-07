using System.Globalization;
using System.Text.Json;
using AwesomeAssertions;
using Trax.Core.Exceptions;
using Trax.Core.Extensions;
using Trax.Effect.Models.JunctionMetadata;
using Trax.Effect.Models.JunctionMetadata.DTOs;
using Trax.Effect.Models.Manifest;
using Trax.Effect.Models.Manifest.DTOs;
using Trax.Effect.Models.Metadata;
using Trax.Effect.Models.Metadata.DTOs;

namespace Trax.Effect.Tests.Integration.UnitTests.Models;

[TestFixture]
public class ModelCoverageGapTests
{
    #region Manifest

    [Test]
    public void Manifest_Create_NameWithNullFullName_Throws()
    {
        // Generic type parameters expose null FullName.
        var genericParam = typeof(GenericMarker<>).GetGenericArguments()[0];
        genericParam.FullName.Should().BeNull();

        var act = () => Manifest.Create(new CreateManifest { Name = genericParam });

        act.Should().Throw<Exception>().WithMessage("*full name*");
    }

    private static class GenericMarker<T>;

    [Test]
    public void Manifest_NameType_ResolvesTypeFromOtherAssembly()
    {
        // Type.GetType only finds types in mscorlib + executing assembly. Forcing
        // resolution via FullName routes through the loaded-assembly fallback path.
        var m = new Manifest { Name = typeof(Manifest).FullName.NotNull() };

        m.NameType.Should().Be(typeof(Manifest));
    }

    [Test]
    public void Manifest_NameType_UnresolvableFullName_Throws()
    {
        var m = new Manifest { Name = "Definitely.Not.A.Real.Type, Ghost" };

        Action act = () => _ = m.NameType;

        act.Should().Throw<TypeLoadException>();
    }

    #endregion

    #region Metadata.AddException

    [Test]
    public void Metadata_AddException_ATrainExceptionWithARecordShapedMessage_KeepsItsOwnTypeAndMessage()
    {
        var meta = NewMetadata();
        var json = JsonSerializer.Serialize(
            new TrainExceptionData
            {
                TrainName = "TName",
                TrainExternalId = "ext",
                Type = "InvalidOperationException",
                Junction = "MyJunction",
                Message = "boom",
                StackTrace = "stack",
                FailureClass = FailureClass.Permanent,
            }
        );

        meta.AddException(new TrainException(json));

        meta.FailureException.Should()
            .Be(nameof(TrainException), "a message is never read as a failure record");
        meta.FailureReason.Should().Be(json);
        meta.FailureJunction.Should().Be("TrainException");
        meta.StackTrace.Should().NotBe("stack");
        meta.FailureClass.Should().Be(FailureClass.Unclassified);
    }

    [Test]
    public void Metadata_AddException_ARebuiltFailure_IsRecordedFromItsRecord()
    {
        var meta = NewMetadata();
        var failure = RebuiltFailure.Mark(
            new TrainException("the remote reply"),
            new TrainExceptionData
            {
                TrainName = "TName",
                TrainExternalId = "ext",
                Type = "InvalidOperationException",
                Junction = "MyJunction",
                Message = "boom",
                StackTrace = "stack",
                FailureClass = FailureClass.Permanent,
            }
        );

        meta.AddException(failure);

        meta.FailureException.Should().Be("InvalidOperationException");
        meta.FailureReason.Should().Be("boom");
        meta.FailureJunction.Should().Be("MyJunction");
        meta.StackTrace.Should().Be("stack");
        meta.FailureClass.Should().Be(FailureClass.Permanent);
    }

    [Test]
    public void Metadata_AddException_ARecordWithNoStackTrace_FallsBackToExceptionStackTrace()
    {
        var meta = NewMetadata();
        Exception ex;
        try
        {
            throw new TrainException("msg");
        }
        catch (Exception e)
        {
            ex = e;
        }
        RebuiltFailure.Mark(
            ex,
            new TrainExceptionData
            {
                TrainName = "TName",
                TrainExternalId = "ext",
                Type = "Boom",
                Junction = "Jx",
                Message = "msg",
                StackTrace = null,
            }
        );

        meta.AddException(ex);

        meta.FailureException.Should().Be("Boom");
        meta.StackTrace.Should().NotBeNullOrEmpty();
    }

    [Test]
    public void Metadata_AddException_ARecordWithAnUndefinedClass_RecordsUnclassified()
    {
        var meta = NewMetadata();
        var failure = RebuiltFailure.Mark(
            new TrainException("m"),
            new TrainExceptionData
            {
                TrainName = "a",
                TrainExternalId = "b",
                Type = "X",
                Junction = "J",
                Message = "m",
                FailureClass = (FailureClass)42,
            }
        );

        meta.AddException(failure);

        meta.FailureClass.Should().Be(FailureClass.Unclassified);
        meta.FailureJunction.Should().Be("J");
    }

    [Test]
    public void Metadata_AddException_OtherExceptionMessageWithClass_LeavesItUnclassified()
    {
        var meta = NewMetadata();

        meta.AddException(new InvalidOperationException(RecordJson((int)FailureClass.Permanent)));

        meta.FailureClass.Should().Be(FailureClass.Unclassified);
    }

    [Test]
    public void Metadata_AddException_ATrainExceptionSubclassWithARecordShapedMessage_KeepsItsOwnType()
    {
        var meta = NewMetadata();
        var json = JsonSerializer.Serialize(
            new TrainExceptionData
            {
                TrainName = "TName",
                TrainExternalId = "ext",
                Type = "SomethingElse",
                Junction = "OtherJunction",
                Message = "other",
                FailureClass = FailureClass.Transient,
            }
        );

        meta.AddException(new DerivedTrainException(json));

        meta.FailureException.Should().Be(nameof(DerivedTrainException));
        meta.FailureReason.Should().Be(json);
        meta.FailureJunction.Should().Be("TrainException");
        meta.FailureClass.Should().Be(FailureClass.Unclassified);
    }

    private sealed class DerivedTrainException(string message) : TrainException(message);

    [Test]
    public void Metadata_AddException_OtherExceptionWithARecordShapedMessage_KeepsItsOwnTypeAndStack()
    {
        var meta = NewMetadata();
        var json = JsonSerializer.Serialize(
            new TrainExceptionData
            {
                TrainName = "TName",
                TrainExternalId = "ext",
                Type = "SomethingElse",
                Junction = "OtherJunction",
                Message = "other",
                StackTrace = "other stack",
            }
        );
        Exception ex;
        try
        {
            throw new InvalidOperationException(json);
        }
        catch (Exception e)
        {
            ex = e;
        }

        meta.AddException(ex);

        meta.FailureException.Should().Be(nameof(InvalidOperationException));
        meta.FailureReason.Should().Be(json);
        meta.FailureJunction.Should().Be("TrainException");
        meta.StackTrace.Should().Be(ex.StackTrace).And.NotContain("other stack");
    }

    [Test]
    public void Metadata_AddException_AttachedDataWithUndefinedClass_RecordsUnclassified()
    {
        var meta = NewMetadata();
        var ex = new InvalidOperationException("boom");
        ex.Data["TrainExceptionData"] = new TrainExceptionData
        {
            TrainName = "a",
            TrainExternalId = "b",
            Type = "InvalidOperationException",
            Junction = "J",
            Message = "boom",
            FailureClass = (FailureClass)42,
        };

        meta.AddException(ex);

        meta.FailureClass.Should().Be(FailureClass.Unclassified);
        meta.FailureJunction.Should().Be("J");
    }

    private static string RecordJson(int failureClass) =>
        "{\"trainName\":\"a\",\"trainExternalId\":\"b\",\"type\":\"X\",\"junction\":\"J\","
        + "\"message\":\"m\",\"failureClass\":"
        + failureClass.ToString(CultureInfo.InvariantCulture)
        + "}";

    private static Metadata NewMetadata() =>
        Metadata.Create(
            new CreateMetadata
            {
                Name = "X",
                ExternalId = Guid.NewGuid().ToString("N"),
                Input = null,
            },
            TestTime.Clock
        );

    #endregion

    #region JunctionMetadata

    [Test]
    public void JunctionMetadata_Create_AssignsTrainExternalIdAndName()
    {
        var meta = NewMetadata();
        var jm = JunctionMetadata.Create(
            new CreateJunctionMetadata
            {
                Name = "Jx",
                ExternalId = Guid.NewGuid().ToString("N"),
                StartTimeUtc = TestTime.UtcDateTime,
                InputType = typeof(int),
                OutputType = typeof(string),
                State = Trax.Core.Functional.EitherStatus.IsRight,
            },
            meta
        );

        jm.Id.Should().Be(0);
        jm.TrainName.Should().Be(meta.Name);
        jm.TrainExternalId.Should().Be(meta.ExternalId);
        jm.HasRan.Should().BeFalse();
    }

    [Test]
    public void JunctionMetadata_Create_WithUnpersistedMetadata_LeavesTrainMetadataIdZero()
    {
        // A train run with no data provider never persists its metadata, so there is no row and
        // no id. The documented value is 0, and nothing throws. The persisted counterpart, where
        // the id is real, is JunctionRunIdentityTests.
        var meta = NewMetadata();
        meta.Id.Should().Be(0, "nothing has persisted this metadata");

        var jm = JunctionMetadata.Create(
            new CreateJunctionMetadata
            {
                Name = "Jx",
                ExternalId = Guid.NewGuid().ToString("N"),
                StartTimeUtc = TestTime.UtcDateTime,
                InputType = typeof(int),
                OutputType = typeof(string),
                State = Trax.Core.Functional.EitherStatus.IsRight,
            },
            meta
        );

        jm.TrainMetadataId.Should().Be(0);
    }

    /// <summary>
    /// Also run filtered on its own: nothing in this class configures the static serializer
    /// options, so alone it shows whether ToString works before any builder has run.
    /// </summary>
    [Test]
    public void JunctionMetadata_ToString_ReturnsJson()
    {
        var meta = NewMetadata();
        var jm = JunctionMetadata.Create(
            new CreateJunctionMetadata
            {
                Name = "Jx",
                ExternalId = Guid.NewGuid().ToString("N"),
                StartTimeUtc = TestTime.UtcDateTime,
                InputType = typeof(int),
                OutputType = typeof(string),
                State = Trax.Core.Functional.EitherStatus.IsRight,
            },
            meta
        );

        var s = jm.ToString();

        s.Should().Contain("Jx");
    }

    #endregion
}
