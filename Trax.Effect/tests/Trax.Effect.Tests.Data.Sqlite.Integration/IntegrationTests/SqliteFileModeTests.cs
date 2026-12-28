using System.Runtime.Versioning;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Trax.Effect.Data.Services.DataContext;
using Trax.Effect.Data.Sqlite.Extensions;
using Trax.Effect.Data.Sqlite.Utils;
using Trax.Effect.Extensions;

namespace Trax.Effect.Tests.Data.Sqlite.Integration.IntegrationTests;

/// <summary>
/// The database file holds every run's input, output and failure, so <c>UseSqlite</c> creates a
/// missing one readable and writable by its owner only, and SQLite gives its <c>-wal</c> and
/// <c>-shm</c> files the same mode. A file that already exists keeps the mode its owner gave it.
/// </summary>
[TestFixture]
[UnsupportedOSPlatform("windows")]
public class SqliteFileModeTests
{
    private const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    private string _directory = "";

    [SetUp]
    public void CreateDirectory()
    {
        // ci-skip-allowed: Unix file modes only; CI runs Linux, so it runs there.
        if (OperatingSystem.IsWindows())
            Assert.Ignore("Unix file modes do not apply on Windows.");

        _directory = Path.Combine(Path.GetTempPath(), $"trax_sqlite_mode_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_directory);
    }

    [TearDown]
    public void DeleteDirectory()
    {
        if (Directory.Exists(_directory))
            Directory.Delete(_directory, recursive: true);
    }

    [Test]
    public async Task A_new_database_and_its_wal_files_are_owner_only()
    {
        var path = Path.Combine(_directory, "trax.db");

        await using (var provider = Build(path))
        {
            // A write, so the -wal and -shm files exist while the connection is open.
            var scope = provider.CreateAsyncScope();
            await using (scope.ConfigureAwait(false))
            {
                var context = scope.ServiceProvider.GetRequiredService<IDataContext>();
                await context.SaveChanges(CancellationToken.None);
                File.GetUnixFileMode(path).Should().Be(OwnerOnly);
                foreach (var companion in new[] { path + "-wal", path + "-shm" })
                    if (File.Exists(companion))
                        File.GetUnixFileMode(companion)
                            .Should()
                            .NotHaveFlag(UnixFileMode.GroupRead)
                            .And.NotHaveFlag(UnixFileMode.OtherRead);
            }
        }

        File.GetUnixFileMode(path).Should().Be(OwnerOnly);
    }

    [Test]
    public async Task An_existing_database_keeps_its_mode()
    {
        var path = Path.Combine(_directory, "existing.db");
        var chosen = OwnerOnly | UnixFileMode.GroupRead | UnixFileMode.OtherRead;
        await File.WriteAllBytesAsync(path, [], CancellationToken.None);
        File.SetUnixFileMode(path, chosen);

        await using (Build(path)) { }

        File.GetUnixFileMode(path)
            .Should()
            .Be(chosen, "Trax does not change a file it did not create");
    }

    [Test]
    public async Task An_in_memory_database_creates_no_file()
    {
        (await SqliteDatabaseFile.CreateOwnerOnlyAsync("Data Source=:memory:")).Should().BeNull();
        (
            await SqliteDatabaseFile.CreateOwnerOnlyAsync(
                "Data Source=shared;Mode=Memory;Cache=Shared"
            )
        )
            .Should()
            .BeNull();
        File.Exists(Path.GetFullPath("shared")).Should().BeFalse();
    }

    [Test]
    public async Task A_read_only_connection_creates_no_file()
    {
        var path = Path.Combine(_directory, "readonly.db");

        (await SqliteDatabaseFile.CreateOwnerOnlyAsync($"Data Source={path};Mode=ReadOnly"))
            .Should()
            .BeNull();

        File.Exists(path).Should().BeFalse();
    }

    private static ServiceProvider Build(string path) =>
        new ServiceCollection()
            .AddTrax(trax => trax.AddEffects(effects => effects.UseSqlite($"Data Source={path}")))
            .BuildServiceProvider();
}
