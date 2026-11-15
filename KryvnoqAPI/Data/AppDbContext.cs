using Microsoft.EntityFrameworkCore;
using KryvnoqAPI.Models;

namespace KryvnoqAPI.Data
{
    public class AppDbContext : DbContext
    {
        public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
        {
        }

        public DbSet<Vulnerability> Vulnerabilities { get; set; } = null!;
        public DbSet<Tutorial> Tutorials { get; set; } = null!;
        public DbSet<Exercise> Exercises { get; set; } = null!;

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
            });
        }
    }
}
