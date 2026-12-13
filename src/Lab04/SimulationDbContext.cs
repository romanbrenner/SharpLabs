using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Lab04;

public sealed class SimulationDbContext(DbContextOptions<SimulationDbContext> options) : DbContext(options)
{
    public DbSet<Semester> Semesters => Set<Semester>();
    public DbSet<TeacherRule> TeacherRules => Set<TeacherRule>();
    public DbSet<SemesterDay> Days => Set<SemesterDay>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        var semester = modelBuilder.Entity<Semester>();
        semester.HasMany(s => s.Rules).WithOne().HasForeignKey(r => r.SemesterId);
        semester.HasMany(s => s.Days).WithOne().HasForeignKey(d => d.SemesterId);

        var rule = modelBuilder.Entity<TeacherRule>();
        rule.HasKey(r => new { r.SemesterId, r.Subject });
        rule.Property(r => r.Rule).HasConversion<string>();

        var day = modelBuilder.Entity<SemesterDay>();
        day.HasKey(d => new { d.SemesterId, d.Day });
        day.Property(d => d.IsExpelled).HasComputedColumnSql("\"ExpelledSubject\" IS NOT NULL", stored: true);
    }
}

public sealed class SimulationDbContextFactory : IDesignTimeDbContextFactory<SimulationDbContext>
{
    public SimulationDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<SimulationDbContext>()
            .UseNpgsql(Environment.GetEnvironmentVariable("ConnectionStrings__SharpLabs"));
        return new SimulationDbContext(options.Options);
    }
}
