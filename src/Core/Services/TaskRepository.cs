using Microsoft.EntityFrameworkCore;
using DomainForgeAgent.Core.Data;
using DomainForgeAgent.Core.Models;
using TaskStatus = DomainForgeAgent.Core.Models.TaskStatus;

namespace DomainForgeAgent.Core.Services;

public interface ITaskRepository
{
    Task<ForgeTask?> GetByIdAsync(string id);
    Task<ForgeTask?> GetByDevOpsIdAsync(int devOpsId);
    Task<List<ForgeTask>> GetPendingTasksAsync();
    Task<List<ForgeTask>> GetTasksByStatusAsync(TaskStatus status);
    Task<List<ForgeTask>> GetAllTasksAsync(int limit = 100);
    Task<bool> ExistsByDevOpsIdAsync(int devOpsId);
    Task<ForgeTask> CreateAsync(ForgeTask task);
    Task UpdateAsync(ForgeTask task);
    Task<TaskStats> GetStatsAsync();
    Task AddLogAsync(string taskId, string level, string message, string? details = null);
    Task<List<TaskLog>> GetLogsAsync(string taskId, int limit = 100);
}

public class TaskRepository : ITaskRepository
{
    private readonly ForgeDbContext _db;

    public TaskRepository(ForgeDbContext db)
    {
        _db = db;
    }

    public async Task<ForgeTask?> GetByIdAsync(string id)
    {
        return await _db.Tasks.FindAsync(id);
    }

    public async Task<ForgeTask?> GetByDevOpsIdAsync(int devOpsId)
    {
        return await _db.Tasks.FirstOrDefaultAsync(t => t.DevOpsId == devOpsId);
    }

    public async Task<List<ForgeTask>> GetPendingTasksAsync()
    {
        return await _db.Tasks
            .Where(t => t.Status == TaskStatus.Pending)
            .OrderBy(t => t.CreatedAt)
            .ToListAsync();
    }

    public async Task<List<ForgeTask>> GetTasksByStatusAsync(TaskStatus status)
    {
        return await _db.Tasks
            .Where(t => t.Status == status)
            .OrderByDescending(t => t.UpdatedAt)
            .ToListAsync();
    }

    public async Task<List<ForgeTask>> GetAllTasksAsync(int limit = 100)
    {
        return await _db.Tasks
            .OrderByDescending(t => t.UpdatedAt)
            .Take(limit)
            .ToListAsync();
    }

    public async Task<bool> ExistsByDevOpsIdAsync(int devOpsId)
    {
        return await _db.Tasks.AnyAsync(t => t.DevOpsId == devOpsId);
    }

    public async Task<ForgeTask> CreateAsync(ForgeTask task)
    {
        _db.Tasks.Add(task);
        await _db.SaveChangesAsync();
        return task;
    }

    public async Task UpdateAsync(ForgeTask task)
    {
        task.UpdatedAt = DateTime.UtcNow;
        _db.Tasks.Update(task);
        await _db.SaveChangesAsync();
    }

    public async Task<TaskStats> GetStatsAsync()
    {
        var all = await _db.Tasks.ToListAsync();
        return new TaskStats
        {
            Total = all.Count,
            Pending = all.Count(t => t.Status == TaskStatus.Pending),
            Running = all.Count(t => t.Status == TaskStatus.Running),
            Completed = all.Count(t => t.Status == TaskStatus.Completed),
            Failed = all.Count(t => t.Status == TaskStatus.Failed)
        };
    }

    public async Task AddLogAsync(string taskId, string level, string message, string? details = null)
    {
        var log = new TaskLog
        {
            TaskId = taskId,
            Level = level,
            Message = message,
            Details = details
        };
        _db.TaskLogs.Add(log);
        await _db.SaveChangesAsync();
    }

    public async Task<List<TaskLog>> GetLogsAsync(string taskId, int limit = 100)
    {
        return await _db.TaskLogs
            .Where(l => l.TaskId == taskId)
            .OrderByDescending(l => l.CreatedAt)
            .Take(limit)
            .ToListAsync();
    }
}
