using Microsoft.EntityFrameworkCore;
using DomainForgeAgent.Core.Models;

namespace DomainForgeAgent.Core.Data;

public class ForgeDbContext : DbContext
{
    public ForgeDbContext(DbContextOptions<ForgeDbContext> options) : base(options) { }

    public DbSet<ForgeTask> Tasks => Set<ForgeTask>();
    public DbSet<TaskLog> TaskLogs => Set<TaskLog>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ForgeTask>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.HasIndex(e => e.DevOpsId);
            entity.HasIndex(e => e.Status);
            entity.Property(e => e.Status).HasConversion<string>();
        });

        modelBuilder.Entity<TaskLog>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.HasIndex(e => e.TaskId);
            entity.HasOne(e => e.Task)
                  .WithMany(t => t.Logs)
                  .HasForeignKey(e => e.TaskId);
        });
    }
}
