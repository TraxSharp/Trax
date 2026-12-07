using Microsoft.Data.Sqlite;

namespace Trax.Effect.Data.Sqlite.Utils;

/// <summary>
/// Creates the database file a connection string names, readable and writable by its owner only,
/// before SQLite opens it.
/// </summary>
/// <remarks>
/// SQLite creates a missing file with the process's umask, often readable by every account on the
/// machine, and creates the <c>-wal</c> and <c>-shm</c> files beside it with the database file's
/// mode. The file holds every run's input, output and failure, so it is created first with mode
/// 0600. A file that exists already is left as it is: its mode is whoever made it's choice. Nothing
/// is done on Windows, for an in-memory or temporary database, for a <c>file:</c> URI or a
/// <c>|DataDirectory|</c> path, for a connection that may not create the file, or when the
/// directory does not exist (SQLite reports that itself).
/// </remarks>
internal static class SqliteDatabaseFile
{
    private const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    /// <summary>
    /// The file <paramref name="connectionString"/> names, created empty with mode 0600 if it is
    /// missing. Returns the path it created, or null when it created nothing.
    /// </summary>
    internal static async Task<string?> CreateOwnerOnlyAsync(string connectionString)
    {
        if (OperatingSystem.IsWindows())
            return null;

        var builder = new SqliteConnectionStringBuilder(connectionString);
        var dataSource = builder.DataSource;

        if (
            builder.Mode is not SqliteOpenMode.ReadWriteCreate
            || string.IsNullOrWhiteSpace(dataSource)
            || string.Equals(dataSource, ":memory:", StringComparison.Ordinal)
            || dataSource.StartsWith("file:", StringComparison.OrdinalIgnoreCase)
            || dataSource.Contains('|', StringComparison.Ordinal)
        )
            return null;

        var path = Path.GetFullPath(dataSource);
        if (File.Exists(path) || !Directory.Exists(Path.GetDirectoryName(path)))
            return null;

        try
        {
            // An empty file is an empty SQLite database. CreateNew, so a file another process made
            // in the meantime is not touched.
            var created = new FileStream(
                path,
                new FileStreamOptions
                {
                    Mode = FileMode.CreateNew,
                    Access = FileAccess.Write,
                    UnixCreateMode = OwnerOnly,
                }
            );
            await created.DisposeAsync().ConfigureAwait(false);
            return path;
        }
        catch (IOException) when (File.Exists(path))
        {
            return null;
        }
    }
}
