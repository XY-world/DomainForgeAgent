namespace DomainForgeAgent.Core.Models;

public enum TaskStatus
{
    Pending,
    Running,
    Completed,
    Failed
}

public class ForgeTask
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public int DevOpsId { get; set; }
    public string? DevOpsUrl { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string RepoUrl { get; set; } = string.Empty;
    public string? BranchName { get; set; }
    public string TemplatePath { get; set; } = ".claude/PROMPT.md";
    public TaskStatus Status { get; set; } = TaskStatus.Pending;
    public string? PrUrl { get; set; }
    public string? ErrorMessage { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? StartedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    
    public ICollection<TaskLog> Logs { get; set; } = new List<TaskLog>();
}

public class TaskLog
{
    public int Id { get; set; }
    public string TaskId { get; set; } = string.Empty;
    public string Level { get; set; } = "info";
    public string Message { get; set; } = string.Empty;
    public string? Details { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    
    public ForgeTask? Task { get; set; }
}

public class ForgeConfig
{
    public string? Repo { get; set; }
    public string? Template { get; set; }
    public string? Requirements { get; set; }
}

public class TaskStats
{
    public int Total { get; set; }
    public int Pending { get; set; }
    public int Running { get; set; }
    public int Completed { get; set; }
    public int Failed { get; set; }
}
