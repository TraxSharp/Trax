using ShopfrontPlain.Scheduling;

namespace ShopfrontPlain.Tests.Scheduling;

[TestFixture]
public class ScheduleDefinitionTests
{
    private static readonly DateTime Created = new(2026, 12, 17, 10, 0, 0, DateTimeKind.Utc);

    private static readonly ScheduleDefinition Report = new("report", "StockReport", new { })
    {
        DailyAtHour = 2,
        ExcludedDates = [new DateOnly(2026, 12, 25)],
        SkipMissed = true,
    };

    private static Schedule Stored() =>
        new()
        {
            Name = "report",
            RunName = "StockReport",
            Input = "{}",
            CreatedAt = Created,
        };

    [Test]
    public void DueOccurrence_Daily_FirstRunsAtTheNextHourAfterItWasCreated()
    {
        var stored = Stored();

        Report
            .DueOccurrence(stored, parentSucceededAt: null, Created.AddHours(12))
            .Should()
            .BeNull();
        Report
            .DueOccurrence(
                stored,
                parentSucceededAt: null,
                new DateTime(2026, 12, 18, 2, 0, 30, DateTimeKind.Utc)
            )
            .Should()
            .Be(new DateTime(2026, 12, 18, 2, 0, 0, DateTimeKind.Utc));
    }

    [Test]
    public void Skips_AnExcludedDate_OrAMissedRun()
    {
        Report
            .Skips(
                new DateTime(2026, 12, 25, 2, 0, 0, DateTimeKind.Utc),
                new DateTime(2026, 12, 25, 2, 0, 1, DateTimeKind.Utc)
            )
            .Should()
            .BeTrue();
        Report
            .Skips(
                new DateTime(2026, 12, 18, 2, 0, 0, DateTimeKind.Utc),
                new DateTime(2026, 12, 18, 9, 0, 0, DateTimeKind.Utc)
            )
            .Should()
            .BeTrue("the shop was down at two, and a missed count is dropped");
        Report
            .Skips(
                new DateTime(2026, 12, 18, 2, 0, 0, DateTimeKind.Utc),
                new DateTime(2026, 12, 18, 2, 0, 1, DateTimeKind.Utc)
            )
            .Should()
            .BeFalse();
    }
}
