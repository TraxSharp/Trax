using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Npgsql.EntityFrameworkCore.PostgreSQL.Infrastructure;
using Trax.Core.Extensions;
using Trax.Effect.Data.Postgres.Extensions;
using Trax.Effect.Data.Postgres.Services.DomainContext;
using Trax.Effect.Data.Services.DomainContext;
using Trax.Effect.Extensions;
using Trax.Effect.Tests.Integration.Fixtures;

namespace Trax.Effect.Tests.Integration.IntegrationTests;

/// <summary>
/// <c>AddDomainDataContext</c> pools only a context built from its options alone: one that takes
/// the caller gets a scoped factory, so each scope's filter reads its own caller. On PostgreSQL a
/// domain context leaves its migrations history where EF puts it unless it opts in to its own
/// schema, and the design-time factory builds one offline.
/// </summary>
[TestFixture]
[NonParallelizable]
public class DomainDataContextRegistrationTests
{
    private const string Schema = "domain_registration_tests";

    private string? _connectionString;

    [SetUp]
    public async Task DropTheSchema()
    {
        var configuration = new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.json", optional: false)
            .Build();
        _connectionString = TestPostgres.WithPort(
            configuration.GetRequiredSection("Configuration")["DatabaseConnectionString"].NotNull()
        );
        await Exec($"DROP SCHEMA IF EXISTS {Schema} CASCADE;");
    }

    [TearDown]
    public async Task DropTheSchemaAfter() =>
        await Exec($"DROP SCHEMA IF EXISTS {Schema} CASCADE;");

    [Test]
    public void A_context_that_takes_the_caller_is_not_pooled()
    {
        var services = new ServiceCollection();

        services.AddDomainDataContext<INoteContext, NoteContext>(o =>
            o.UseNpgsql(_connectionString)
        );

        services
            .Single(d => d.ServiceType == typeof(IDbContextFactory<NoteContext>))
            .Lifetime.Should()
            .Be(ServiceLifetime.Scoped);
        services.Should().NotContain(d => d.ServiceType.Name.StartsWith("IDbContextPool"));
    }

    [Test]
    public void A_context_built_from_its_options_alone_is_pooled()
    {
        var services = new ServiceCollection();

        services.AddDomainDataContext<IPlainContext, PlainContext>(o =>
            o.UseNpgsql(_connectionString)
        );

        services.Should().Contain(d => d.ServiceType.Name.StartsWith("IDbContextPool"));
    }

    [Test]
    public async Task Two_callers_each_see_their_own_rows()
    {
        var services = new ServiceCollection();
        services.AddScoped<NoteCaller>();
        services.AddDomainDataContext<INoteContext, NoteContext>(o =>
            o.UseNpgsql(_connectionString)
        );
        var provider = services.BuildServiceProvider();
        await using var providerDisposal = provider.ConfigureAwait(false);
        await provider.EnsureSchemaCreatedAsync<NoteContext>();
        await Exec(
            $"INSERT INTO {Schema}.notes (owner, text) VALUES ('ann', 'a1'), ('bob', 'b1'), ('ann', 'a2');"
        );

        (await NotesOf(provider, "ann")).Should().BeEquivalentTo("a1", "a2");
        (await NotesOf(provider, "bob")).Should().BeEquivalentTo("b1");
    }

    [Test]
    public void By_default_the_history_table_stays_where_ef_puts_it_whether_pooled_or_not()
    {
        var services = new ServiceCollection();
        services.AddDomainDataContext<IPlainContext, PlainContext>(o =>
            o.UseNpgsql(_connectionString)
        );
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        using var unpooled = new CallerOnlyContext(
            new DbContextOptionsBuilder<CallerOnlyContext>().UseNpgsql(_connectionString).Options,
            NoteCaller.Nobody
        );

        var pooled = (PlainContext)scope.ServiceProvider.GetRequiredService<IPlainContext>();

        HistorySchemaOf(pooled).Should().BeNull();
        HistorySchemaOf(unpooled).Should().BeNull();
    }

    [Test]
    public void A_context_that_opts_in_keeps_its_history_in_its_schema_whether_pooled_or_not()
    {
        var services = new ServiceCollection();
        services.AddScoped<NoteCaller>();
        services.AddDomainDataContext<INoteContext, NoteContext>(o =>
            o.UseNpgsql(_connectionString)
        );
        services.AddDomainDataContext<IOwnHistoryContext, OwnHistoryContext>(o =>
            o.UseNpgsql(_connectionString)
        );
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        var scoped = (NoteContext)scope.ServiceProvider.GetRequiredService<INoteContext>();
        var pooled = (OwnHistoryContext)
            scope.ServiceProvider.GetRequiredService<IOwnHistoryContext>();

        HistorySchemaOf(scoped).Should().Be(Schema);
        HistorySchemaOf(pooled).Should().Be(Schema);
    }

    [Test]
    public void A_history_table_the_options_name_is_kept_by_a_context_that_opts_in()
    {
        var services = new ServiceCollection();
        services.AddScoped<NoteCaller>();
        services.AddDomainDataContext<INoteContext, NoteContext>(o =>
            o.UseNpgsql(_connectionString, NamedHistory)
        );
        services.AddDomainDataContext<IOwnHistoryContext, OwnHistoryContext>(o =>
            o.UseNpgsql(_connectionString, NamedHistory)
        );
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        var scoped = (NoteContext)scope.ServiceProvider.GetRequiredService<INoteContext>();
        var pooled = (OwnHistoryContext)
            scope.ServiceProvider.GetRequiredService<IOwnHistoryContext>();

        HistorySchemaOf(scoped).Should().Be("elsewhere");
        HistorySchemaOf(pooled).Should().Be("elsewhere");
    }

    [Test]
    public void The_design_time_factory_builds_the_context_from_its_options_alone()
    {
        using var context = new NoteContextFactory().CreateDbContext([]);

        HistorySchemaOf(context).Should().Be(Schema);
        context.Model.FindEntityType(typeof(Note)).NotNull().GetSchema().Should().Be(Schema);
    }

    [Test]
    public void The_design_time_factory_refuses_a_context_it_cannot_build_from_its_options()
    {
        var build = () => new CallerOnlyContextFactory().CreateDbContext([]);

        build
            .Should()
            .Throw<InvalidOperationException>()
            .WithMessage("*CallerOnlyContext has no public constructor*");
    }

    [Test]
    public void A_host_the_ef_tools_build_does_not_migrate_trax()
    {
        // Nothing listens on port 1, so a migration would fail the registration.
        const string unreachable = "Host=127.0.0.1;Port=1;Database=nowhere;Timeout=2";
        var register = () =>
            new ServiceCollection().AddTrax(trax =>
                trax.AddEffects(effects => effects.UsePostgres(unreachable))
            );

        EF.IsDesignTime = true;
        try
        {
            register.Should().NotThrow();
        }
        finally
        {
            EF.IsDesignTime = false;
        }
        register.Should().Throw<Exception>();
    }

    private static void NamedHistory(NpgsqlDbContextOptionsBuilder npgsql) =>
        npgsql.MigrationsHistoryTable("__EFMigrationsHistory", "elsewhere");

    private static string? HistorySchemaOf(DbContext context) =>
        context
            .GetService<IDbContextOptions>()
            .Extensions.OfType<RelationalOptionsExtension>()
            .Single()
            .MigrationsHistoryTableSchema;

    private static async Task<List<string>> NotesOf(IServiceProvider provider, string caller)
    {
        var scope = provider.CreateAsyncScope();
        await using var scopeDisposal = scope.ConfigureAwait(false);
        scope.ServiceProvider.GetRequiredService<NoteCaller>().Name = caller;
        var db = scope.ServiceProvider.GetRequiredService<INoteContext>();
        return await db.Notes.Select(n => n.Text).ToListAsync().ConfigureAwait(false);
    }

    private async Task Exec(string sql)
    {
        var connection = new NpgsqlConnection(_connectionString.NotNull());
        await using var connectionDisposal = connection.ConfigureAwait(false);
        await connection.OpenAsync().ConfigureAwait(false);
        var command = new NpgsqlCommand(sql, connection);
        await using var commandDisposal = command.ConfigureAwait(false);
        await command.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    public sealed class Note
    {
        public int Id { get; set; }
        public required string Owner { get; set; }
        public required string Text { get; set; }
    }

    /// <summary>The caller of a scope, set by the test.</summary>
    public sealed class NoteCaller
    {
        public static readonly NoteCaller Nobody = new();

        public string? Name { get; set; }
    }

    public interface INoteContext : IDomainDataContext
    {
        DbSet<Note> Notes { get; }
    }

    public interface IPlainContext : IDomainDataContext;

    public interface IOwnHistoryContext : IDomainDataContext;

    /// <summary>A context whose filter reads the caller of the scope that built it.</summary>
    public sealed class NoteContext : DomainDataContext<NoteContext>, INoteContext
    {
        private readonly NoteCaller _caller;

        [ActivatorUtilitiesConstructor]
        public NoteContext(DbContextOptions<NoteContext> options, NoteCaller caller)
            : base(options) => _caller = caller;

        public NoteContext(DbContextOptions<NoteContext> options)
            : this(options, NoteCaller.Nobody) { }

        public DbSet<Note> Notes => Set<Note>();

        protected override string Schema => DomainDataContextRegistrationTests.Schema;

        protected override bool MigrationsHistoryInSchema => true;

        protected override void ConfigureModel(ModelBuilder modelBuilder) =>
            modelBuilder.Entity<Note>(e =>
            {
                e.ToTable("notes");
                e.Property(n => n.Id).HasColumnName("id");
                e.Property(n => n.Owner).HasColumnName("owner");
                e.Property(n => n.Text).HasColumnName("text");
                e.HasQueryFilter(n => _caller.Name != null && n.Owner == _caller.Name);
            });
    }

    public sealed class PlainContext(DbContextOptions<PlainContext> options)
        : DomainDataContext<PlainContext>(options),
            IPlainContext
    {
        protected override string Schema => DomainDataContextRegistrationTests.Schema;

        protected override void ConfigureModel(ModelBuilder modelBuilder) { }
    }

    /// <summary>A pooled context that keeps its migrations history in its own schema.</summary>
    public sealed class OwnHistoryContext(DbContextOptions<OwnHistoryContext> options)
        : DomainDataContext<OwnHistoryContext>(options),
            IOwnHistoryContext
    {
        protected override string Schema => DomainDataContextRegistrationTests.Schema;

        protected override bool MigrationsHistoryInSchema => true;

        protected override void ConfigureModel(ModelBuilder modelBuilder) { }
    }

    /// <summary>A context with no constructor the design-time factory can call.</summary>
    public sealed class CallerOnlyContext(
        DbContextOptions<CallerOnlyContext> options,
        NoteCaller caller
    ) : DomainDataContext<CallerOnlyContext>(options)
    {
        public NoteCaller Caller { get; } = caller;

        protected override string Schema => DomainDataContextRegistrationTests.Schema;

        protected override void ConfigureModel(ModelBuilder modelBuilder) { }
    }

    public sealed class NoteContextFactory : DomainDataContextDesignTimeFactory<NoteContext>;

    public sealed class CallerOnlyContextFactory
        : DomainDataContextDesignTimeFactory<CallerOnlyContext>;
}
