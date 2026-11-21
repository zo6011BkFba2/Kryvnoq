using Microsoft.EntityFrameworkCore;
using KryvnoqAPI.Models;

namespace KryvnoqAPI.Data
{
    // Keep all persisted product content in one context so imports, triage, and authoring share the same database configuration.
    public class AppDbContext : DbContext
    {
        // The options are supplied by DI, allowing the same model to use the configured SQLite database in production and tests.
        public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
        {
        }

        // Raw evidence and analyst disposition are persisted with each imported finding.
        public DbSet<Vulnerability> Vulnerabilities { get; set; } = null!;
        // Seeded on a new installation; user changes are preserved on later starts.
        public DbSet<Tutorial> Tutorials { get; set; } = null!;
        // Exercises are stored rather than reconstructed in the frontend so custom content survives restarts.
        public DbSet<Exercise> Exercises { get; set; } = null!;

        // The unique key is the final cross-request guard against duplicate scan rows, beyond parser-side batch checks.
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            modelBuilder.Entity<Vulnerability>(entity =>
            {
                entity.HasKey(e => e.ID);
                entity.Property(e => e.CVE).HasMaxLength(100);
                entity.Property(e => e.PluginId).HasMaxLength(100);
                entity.Property(e => e.PluginName).HasMaxLength(500);
                entity.Property(e => e.Host).HasMaxLength(200);
                entity.Property(e => e.Severity).HasMaxLength(50);
                entity.Property(e => e.Status).HasMaxLength(50);
                entity.Property(e => e.Description);
                entity.Property(e => e.Evidence);
                entity.Property(e => e.Remediation);
                entity.Property(e => e.TriageNote).HasMaxLength(4000);
                entity.Property(e => e.DeduplicationKey).HasMaxLength(64).IsRequired();
                entity.HasIndex(e => e.DeduplicationKey).IsUnique();
            });

            modelBuilder.Entity<Tutorial>(entity =>
            {
                entity.HasKey(e => e.ID);
                entity.Property(e => e.Title).HasMaxLength(250);
            });

            modelBuilder.Entity<Exercise>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasMaxLength(100);
                entity.Property(e => e.Title).HasMaxLength(250).IsRequired();
                entity.Property(e => e.Difficulty).HasMaxLength(50).IsRequired();
                entity.Property(e => e.Scenario).IsRequired();
                entity.Property(e => e.Question).IsRequired();
                entity.Property(e => e.OptionsJson).IsRequired();
                entity.Property(e => e.CorrectAnswer).IsRequired();
                entity.Property(e => e.Explanation).IsRequired();
                entity.Property(e => e.ExerciseType).HasMaxLength(32).IsRequired();
                entity.Property(e => e.ArtifactContent);
                entity.HasOne(e => e.Tutorial)
                    .WithMany()
                    .HasForeignKey(e => e.TutorialId)
                    .OnDelete(DeleteBehavior.SetNull);
            });
        }
    }
}
