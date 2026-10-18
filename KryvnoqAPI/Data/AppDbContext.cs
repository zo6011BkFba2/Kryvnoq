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

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            modelBuilder.Entity<Vulnerability>(entity =>
            {
                entity.HasKey(e => e.ID);
                entity.Property(e => e.CVE).HasMaxLength(100);
                entity.Property(e => e.Host).HasMaxLength(200);
                entity.Property(e => e.Severity).HasMaxLength(50);
                entity.Property(e => e.Status).HasMaxLength(50);
            });

            modelBuilder.Entity<Tutorial>(entity =>
            {
                entity.HasKey(e => e.ID);
                entity.Property(e => e.Title).HasMaxLength(250);
            });
        }
    }
}
